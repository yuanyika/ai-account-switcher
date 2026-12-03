using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal static class DetachedLauncher
{
    private const uint STARTF_USESTDHANDLES = 0x00000100u;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400u;
    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000u;
    private const uint CREATE_NO_WINDOW = 0x08000000u;
    private static readonly IntPtr PROC_THREAD_ATTRIBUTE_HANDLE_LIST = new IntPtr(0x00020002);

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool Inherit;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string Reserved, Desktop, Title;
        public uint X, Y, XSize, YSize, XChars, YChars, Fill, Flags;
        public ushort Show, ReservedBytes;
        public IntPtr ReservedPtr, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string name, uint access, uint share,
        ref SecurityAttributes security, uint mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string application, StringBuilder command,
        IntPtr processSecurity, IntPtr threadSecurity, bool inherit, uint flags,
        IntPtr environment, string directory, ref StartupInfoEx startup, out ProcessInfo process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr attribute,
        IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Launches a process with fresh NUL stdin/stdout/stderr handles restricted via
    /// PROC_THREAD_ATTRIBUTE_HANDLE_LIST so no unrelated parent handles leak and
    /// Electron / Node child apps never crash with EPIPE when the switcher exits.
    /// </summary>
    public static int Start(ProcessStartInfo info)
    {
        IntPtr input = IntPtr.Zero;
        IntPtr output = IntPtr.Zero;
        IntPtr environment = IntPtr.Zero;
        IntPtr attrList = IntPtr.Zero;
        IntPtr handleArrayPtr = IntPtr.Zero;
        bool attrListInitialized = false;
        ProcessInfo process = new ProcessInfo();
        try
        {
            var security = new SecurityAttributes
            {
                Length = Marshal.SizeOf(typeof(SecurityAttributes)),
                Inherit = true
            };
            input = CreateFile("NUL", 0x80000000u, 3u, ref security, 3u, 128u, IntPtr.Zero);
            output = CreateFile("NUL", 0x40000000u, 3u, ref security, 3u, 128u, IntPtr.Zero);
            if (input == new IntPtr(-1) || output == new IntPtr(-1))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    I18n.T("Failed to detach child standard handles.", "无法分离应用标准句柄。"));
            }

            IntPtr listSize = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref listSize);
            attrList = Marshal.AllocHGlobal(listSize);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref listSize))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    I18n.T("Failed to initialize process attribute list.", "无法初始化子进程属性列表。"));
            }
            attrListInitialized = true;

            IntPtr[] inheritedHandles = new[] { input, output };
            int handleBytes = IntPtr.Size * inheritedHandles.Length;
            handleArrayPtr = Marshal.AllocHGlobal(handleBytes);
            Marshal.Copy(inheritedHandles, 0, handleArrayPtr, inheritedHandles.Length);
            if (!UpdateProcThreadAttribute(attrList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                handleArrayPtr, new IntPtr(handleBytes), IntPtr.Zero, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    I18n.T("Failed to restrict child inherited handle list.", "无法限制子进程继承句柄列表。"));
            }

            var entries = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in info.EnvironmentVariables.Keys)
                entries[name] = info.EnvironmentVariables[name];

            var block = new StringBuilder();
            foreach (var entry in entries)
                block.Append(entry.Key).Append('=').Append(entry.Value).Append('\0');
            block.Append('\0');
            environment = Marshal.StringToHGlobalUni(block.ToString());

            var startup = new StartupInfoEx
            {
                StartupInfo = new StartupInfo
                {
                    Size = Marshal.SizeOf(typeof(StartupInfoEx)),
                    Flags = STARTF_USESTDHANDLES,
                    Input = input,
                    Output = output,
                    Error = output
                },
                AttributeList = attrList
            };

            string cmd = "\"" + info.FileName + "\"" + (String.IsNullOrEmpty(info.Arguments) ? "" : " " + info.Arguments);
            uint flags = CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT | EXTENDED_STARTUPINFO_PRESENT;
            if (!CreateProcess(info.FileName, new StringBuilder(cmd), IntPtr.Zero, IntPtr.Zero,
                true, flags, environment, info.WorkingDirectory, ref startup, out process))
            {
                int err = Marshal.GetLastWin32Error();
                throw new SwitchError(I18n.F(
                    "Failed to launch process (Win32 error {0}).",
                    "无法启动进程（Win32 错误码 {0}）。", err));
            }
            return (int)process.ProcessId;
        }
        finally
        {
            if (process.Thread != IntPtr.Zero) CloseHandle(process.Thread);
            if (process.Process != IntPtr.Zero) CloseHandle(process.Process);
            if (attrListInitialized) DeleteProcThreadAttributeList(attrList);
            if (attrList != IntPtr.Zero) Marshal.FreeHGlobal(attrList);
            if (handleArrayPtr != IntPtr.Zero) Marshal.FreeHGlobal(handleArrayPtr);
            if (environment != IntPtr.Zero) Marshal.FreeHGlobal(environment);
            if (input != IntPtr.Zero && input != new IntPtr(-1)) CloseHandle(input);
            if (output != IntPtr.Zero && output != new IntPtr(-1)) CloseHandle(output);
        }
    }

    public static ProcessStartInfo BuildVerifiedScriptOrExeStartInfo(string targetPath, string extraArgs, bool hiddenWindow)
    {
        if (String.IsNullOrWhiteSpace(targetPath))
            throw new SwitchError(I18n.T("Launcher path is empty.", "启动器路径为空。"));

        string trimmed = targetPath.Trim();
        if (!Path.IsPathRooted(trimmed))
        {
            throw new SwitchError(I18n.T(
                "Configured launcher or hook path must be an absolute file path.",
                "自定义启动器或钩子必须填写完整绝对文件路径。"));
        }
        SecurityPrimitives.RejectReparse(trimmed);
        if (!File.Exists(trimmed))
        {
            throw new SwitchError(I18n.T(
                "Configured launcher or hook file does not exist.",
                "找不到设置中指定的启动器或钩子文件。"));
        }

        string systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string ext = Path.GetExtension(trimmed).ToLowerInvariant();
        string args = (extraArgs ?? "").Trim();
        string workDir = Path.GetDirectoryName(trimmed);

        if (ext == ".ps1")
        {
            return new ProcessStartInfo
            {
                FileName = Path.Combine(systemDir, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + trimmed + "\"" + (args.Length > 0 ? " " + args : ""),
                UseShellExecute = false,
                CreateNoWindow = hiddenWindow,
                WindowStyle = hiddenWindow ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
                WorkingDirectory = workDir
            };
        }
        if (ext == ".cmd" || ext == ".bat")
        {
            // Batch scripts execute via cmd.exe /c; any extra arguments follow cmd.exe command-line semantics.
            return new ProcessStartInfo
            {
                FileName = Path.Combine(systemDir, "cmd.exe"),
                Arguments = "/d /c \"\"" + trimmed + "\"" + (args.Length > 0 ? " " + args : "") + "\"",
                UseShellExecute = false,
                CreateNoWindow = hiddenWindow,
                WindowStyle = hiddenWindow ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
                WorkingDirectory = workDir
            };
        }
        if (ext == ".vbs")
        {
            return new ProcessStartInfo
            {
                FileName = Path.Combine(systemDir, "wscript.exe"),
                Arguments = "//B //NoLogo \"" + trimmed + "\"" + (args.Length > 0 ? " " + args : ""),
                UseShellExecute = false,
                CreateNoWindow = hiddenWindow,
                WindowStyle = hiddenWindow ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
                WorkingDirectory = workDir
            };
        }
        return new ProcessStartInfo
        {
            FileName = trimmed,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = hiddenWindow,
            WindowStyle = hiddenWindow ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
            WorkingDirectory = workDir
        };
    }

    public static string TryRunPostLaunchHook(string command, string arguments)
    {
        if (String.IsNullOrWhiteSpace(command)) return null;
        try
        {
            var psi = BuildVerifiedScriptOrExeStartInfo(command, arguments, true);
            Process.Start(psi);
            return null;
        }
        catch
        {
            return I18n.T(
                " (Note: optional post-launch hook failed to start; main client is unaffected.)",
                "（注意：可选启动后钩子命令未能运行，不影响主客户端使用。）");
        }
    }
}
