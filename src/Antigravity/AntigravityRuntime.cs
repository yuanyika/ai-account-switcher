using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

internal enum AgyClientState
{
    Idle,
    DesktopOpen,
    DesktopBackground,
    ServiceOccupied,
    Unknown
}

internal sealed class AgyClientStatus
{
    public AgyClientState State;
    public int DesktopProcessCount;
    public int VerifiedWindowCount;
    public int LanguageServerCount;
    public int AgyCliCount;
    public string DetailText;

    public bool IsRunning
    {
        get { return State != AgyClientState.Idle; }
    }

    public bool HasVerifiedWindow
    {
        get { return VerifiedWindowCount > 0; }
    }

    public bool EqualsStatus(AgyClientStatus other)
    {
        if (other == null) return false;
        return State == other.State
            && DesktopProcessCount == other.DesktopProcessCount
            && VerifiedWindowCount == other.VerifiedWindowCount
            && LanguageServerCount == other.LanguageServerCount
            && AgyCliCount == other.AgyCliCount;
    }
}

internal sealed class AgyLaunchResult
{
    public bool ConfirmedRunning;
    public string HookNotice;
}

internal sealed class AntigravityRuntime
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    private const uint GW_OWNER = 4;
    private const uint WM_CLOSE = 0x0010;
    private const int SW_RESTORE = 9;
    private const int SW_SHOW = 5;

    private readonly string profileRoot;
    private readonly SettingsStore settings;
    private readonly string userDataDir;
    private readonly int currentSessionId;

    public AntigravityRuntime(string userProfileRoot, SettingsStore settingsStore)
    {
        profileRoot = Path.GetFullPath(userProfileRoot);
        settings = settingsStore;
        userDataDir = Path.Combine(profileRoot, @"AppData\Roaming\Antigravity");
        using (var self = Process.GetCurrentProcess())
            currentSessionId = self.SessionId;
    }

    public string UserDataDir { get { return userDataDir; } }

    public string TryAutoDetectExePath()
    {
        string[] candidates = new[]
        {
            Path.Combine(profileRoot, @"AppData\Local\Programs\antigravity\Antigravity.exe"),
            Path.Combine(profileRoot, @"AppData\Local\Programs\Antigravity\Antigravity.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Antigravity\Antigravity.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Antigravity\Antigravity.exe")
        };
        foreach (string path in candidates)
        {
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                return path;
        }
        return null;
    }

    public string ResolveExePath()
    {
        settings.EnsureLoadedClean();
        string configured = settings.Current.ClientExecutablePath;
        if (!String.IsNullOrWhiteSpace(configured))
        {
            if (!Path.IsPathRooted(configured))
                throw new SwitchError(I18n.T("Configured Antigravity.exe path must be absolute.", "Antigravity.exe 路径必须为完整绝对路径。"));
            SecurityPrimitives.RejectReparse(configured);
            if (!File.Exists(configured))
                throw new SwitchError(I18n.T("Configured Antigravity.exe path does not exist.", "设置中指定的 Antigravity.exe 路径不存在。"));
            return configured;
        }

        string detected = TryAutoDetectExePath();
        if (!String.IsNullOrEmpty(detected))
        {
            SecurityPrimitives.RejectReparse(detected);
            return detected;
        }

        throw new SwitchError(I18n.T(
            "Antigravity.exe could not be found automatically. Please select it in Settings.",
            "未能自动检测到 Antigravity.exe，请在右上角「设置」中手动指定安装路径。"));
    }

    public AgyClientStatus GetClientStatus()
    {
        Process[] desktop = null;
        Process[] ls = null;
        Process[] cli = null;
        try
        {
            desktop = FilterCurrentSession(Process.GetProcessesByName("Antigravity"));
            ls = FilterCurrentSession(Process.GetProcessesByName("language_server"));
            cli = FilterCurrentSession(Process.GetProcessesByName("agy"));

            string expectedExe = GetExpectedExePathNoThrow();
            var verifiedHandles = FindVerifiedDesktopWindows(desktop, expectedExe);
            int verifiedWindows = verifiedHandles.Count;

            var parts = new List<string>();
            if (desktop.Length > 0) parts.Add("Antigravity ×" + desktop.Length);
            if (ls.Length > 0) parts.Add("language_server ×" + ls.Length);
            if (cli.Length > 0) parts.Add("agy ×" + cli.Length);

            var status = new AgyClientStatus
            {
                DesktopProcessCount = desktop.Length,
                VerifiedWindowCount = verifiedWindows,
                LanguageServerCount = ls.Length,
                AgyCliCount = cli.Length,
                DetailText = parts.Count == 0
                    ? I18n.T("No related client processes running", "无相关客户端进程运行")
                    : String.Join(" · ", parts)
            };

            if (verifiedWindows > 0) status.State = AgyClientState.DesktopOpen;
            else if (desktop.Length > 0) status.State = AgyClientState.DesktopBackground;
            else if (ls.Length > 0 || cli.Length > 0) status.State = AgyClientState.ServiceOccupied;
            else status.State = AgyClientState.Idle;
            return status;
        }
        catch (Exception)
        {
            return new AgyClientStatus
            {
                State = AgyClientState.Unknown,
                DetailText = I18n.T(
                    "Unable to verify process state (writes paused for safety)",
                    "无法核实进程状态（已按安全策略暂停写入）")
            };
        }
        finally
        {
            DisposeAll(desktop);
            DisposeAll(ls);
            DisposeAll(cli);
        }
    }

    public void AssertIdle()
    {
        var st = GetClientStatus();
        if (!st.IsRunning) return;
        if (st.State == AgyClientState.Unknown)
        {
            throw new SwitchError(I18n.T(
                "Unable to confirm Antigravity process state; writes blocked for safety.",
                "无法确认 Antigravity 相关进程状态，已按安全策略阻止写入。"));
        }
        if (st.State == AgyClientState.DesktopBackground)
        {
            throw new SwitchError(I18n.F(
                "Antigravity is still running in the background or tray ({0}). Press Ctrl+Q or Quit from the tray before switching (processes are never force-killed).",
                "Antigravity 仍在托盘或后台驻留（{0}）。请按 Ctrl+Q 或从托盘菜单选择 Quit 完全退出后再切换，程序不会强杀进程。",
                st.DetailText));
        }
        if (st.State == AgyClientState.ServiceOccupied)
        {
            throw new SwitchError(I18n.F(
                "language_server or agy CLI is still running ({0}). Close related terminals or wait for background services to exit (processes are never force-killed).",
                "检测到 language_server 或 agy 进程仍在运行（{0}）。请先退出相关终端或等待后台服务退出后再切换，程序不会强杀进程。",
                st.DetailText));
        }
        throw new SwitchError(I18n.F(
            "Antigravity is currently running ({0}). Save your work and exit cleanly before switching (processes are never force-killed).",
            "Antigravity 正在运行（{0}）。请先保存工作并完全退出后再切换，程序不会强杀进程。",
            st.DetailText));
    }

    public bool BringDesktopToFront()
    {
        Process[] desktop = null;
        try
        {
            desktop = FilterCurrentSession(Process.GetProcessesByName("Antigravity"));
            var handles = FindVerifiedDesktopWindows(desktop, GetExpectedExePathNoThrow());
            foreach (IntPtr h in handles)
            {
                ShowWindowAsync(h, IsIconic(h) ? SW_RESTORE : SW_SHOW);
                SetForegroundWindow(h);
                return true;
            }
            return false;
        }
        catch { return false; }
        finally { DisposeAll(desktop); }
    }

    public async Task<AgyClientStatus> RequestGracefulCloseAsync(CancellationToken token)
    {
        Process[] desktop = null;
        try
        {
            desktop = FilterCurrentSession(Process.GetProcessesByName("Antigravity"));
            var handles = FindVerifiedDesktopWindows(desktop, GetExpectedExePathNoThrow());
            foreach (IntPtr h in handles)
            {
                try { PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
                catch { }
            }
        }
        finally { DisposeAll(desktop); }

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 6000)
        {
            token.ThrowIfCancellationRequested();
            var st = GetClientStatus();
            if (!st.IsRunning) return st;
            await Task.Delay(250, token);
        }
        return GetClientStatus();
    }

    public AgyLaunchResult StartApp()
    {
        settings.EnsureLoadedClean();
        string customLauncher = settings.Current.CustomLauncherPath;
        if (!String.IsNullOrWhiteSpace(customLauncher))
        {
            var lsi = DetachedLauncher.BuildVerifiedScriptOrExeStartInfo(customLauncher, settings.Current.CustomLauncherArgs, true);
            settings.ApplyProxyEnvironment(lsi, true);
            using (var proc = Process.Start(lsi))
            {
                if (proc != null && proc.WaitForExit(15000) && proc.ExitCode != 0)
                {
                    throw new SwitchError(I18n.F(
                        "Custom launcher exited with error code {0}.",
                        "自定义启动器返回异常退出码 {0}。", proc.ExitCode));
                }
            }
        }
        else
        {
            string exePath = ResolveExePath();
            var args = new List<string>();
            if (settings.EffectiveProxyMode == ProxyMode.None)
            {
                args.Add("--no-proxy-server");
            }
            else if (settings.EffectiveProxyMode == ProxyMode.Custom)
            {
                string customProxy = settings.GetValidatedCustomProxyOrThrow();
                args.Add("--proxy-server=" + customProxy);
                args.Add("--proxy-bypass-list=\"localhost;127.0.0.1;[::1]\"");
            }
            args.Add("--user-data-dir=\"" + userDataDir + "\"");

            var si = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exePath),
                Arguments = String.Join(" ", args)
            };
            si.EnvironmentVariables["USERPROFILE"] = profileRoot;
            si.EnvironmentVariables["HOME"] = profileRoot;
            si.EnvironmentVariables["APPDATA"] = Path.Combine(profileRoot, @"AppData\Roaming");
            si.EnvironmentVariables["LOCALAPPDATA"] = Path.Combine(profileRoot, @"AppData\Local");
            settings.ApplyProxyEnvironment(si, false);

            DetachedLauncher.Start(si);
        }

        bool confirmed = false;
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 3500)
        {
            if (GetClientStatus().IsRunning) { confirmed = true; break; }
            Thread.Sleep(200);
        }

        string hookNotice = DetachedLauncher.TryRunPostLaunchHook(
            settings.Current.PostLaunchCommand,
            settings.Current.PostLaunchArgs);
        return new AgyLaunchResult { ConfirmedRunning = confirmed, HookNotice = hookNotice };
    }

    private Process[] FilterCurrentSession(Process[] all)
    {
        if (all == null || all.Length == 0) return new Process[0];
        var kept = new List<Process>();
        foreach (var p in all)
        {
            bool match = false;
            try { match = p.SessionId == currentSessionId; }
            catch { }
            if (match) kept.Add(p);
            else p.Dispose();
        }
        return kept.ToArray();
    }

    private string GetExpectedExePathNoThrow()
    {
        string configured = settings.Current.ClientExecutablePath;
        if (!String.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        return TryAutoDetectExePath();
    }

    private List<IntPtr> FindVerifiedDesktopWindows(Process[] desktop, string expectedExePath)
    {
        var result = new List<IntPtr>();
        // Strict rule: never signal windows if expected installation path cannot be verified!
        if (desktop == null || desktop.Length == 0 || String.IsNullOrEmpty(expectedExePath)) return result;

        var verifiedPids = new HashSet<uint>();
        foreach (var p in desktop)
        {
            if (IsVerifiedDesktopProcess(p, expectedExePath))
                verifiedPids.Add((uint)p.Id);
        }
        if (verifiedPids.Count == 0) return result;

        try
        {
            EnumWindows((hWnd, lParam) =>
            {
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (!verifiedPids.Contains(pid)) return true;
                if (!IsWindowVisible(hWnd)) return true;
                if (GetWindow(hWnd, GW_OWNER) != IntPtr.Zero) return true;
                result.Add(hWnd);
                return true;
            }, IntPtr.Zero);
        }
        catch { }

        if (result.Count == 0)
        {
            foreach (var p in desktop)
            {
                if (!verifiedPids.Contains((uint)p.Id)) continue;
                IntPtr h = SafeMainWindowHandle(p);
                if (h != IntPtr.Zero) result.Add(h);
            }
        }
        return result;
    }

    private bool IsVerifiedDesktopProcess(Process p, string expectedExePath)
    {
        try
        {
            if (p.SessionId != currentSessionId) return false;
            if (String.IsNullOrEmpty(expectedExePath)) return false;
            string path = p.MainModule == null ? null : p.MainModule.FileName;
            if (String.IsNullOrEmpty(path)) return false;
            return String.Equals(Path.GetFullPath(path), Path.GetFullPath(expectedExePath), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static IntPtr SafeMainWindowHandle(Process p)
    {
        try { return p.MainWindowHandle; }
        catch { return IntPtr.Zero; }
    }

    private static void DisposeAll(Process[] list)
    {
        if (list == null) return;
        foreach (var p in list)
            if (p != null) p.Dispose();
    }
}
