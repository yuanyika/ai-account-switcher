// App-server quota flow adapted from Gerson369/chatgpt-codex-switch (MIT). See LICENSE and NOTICE.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

internal enum ClientState
{
    Idle,
    LauncherBusy,
    DesktopOpen,
    DesktopBackground,
    ExternalCodexOnly
}

internal sealed class ClientStatus
{
    public ClientState State;
    public int DesktopWindowCount;
    public int DesktopProcessCount;
    public int VerifiedDesktopCount;
    public int CodexProcessCount;
    public int LauncherProcessCount;

    public bool IsRunning
    {
        get { return DesktopProcessCount > 0 || CodexProcessCount > 0 || LauncherProcessCount > 0; }
    }

    public bool HasDesktopWindow
    {
        get { return DesktopWindowCount > 0; }
    }

    public bool EqualsStatus(ClientStatus other)
    {
        if (other == null) return false;
        return State == other.State
            && DesktopWindowCount == other.DesktopWindowCount
            && DesktopProcessCount == other.DesktopProcessCount
            && VerifiedDesktopCount == other.VerifiedDesktopCount
            && CodexProcessCount == other.CodexProcessCount
            && LauncherProcessCount == other.LauncherProcessCount;
    }

    public string DetailText
    {
        get
        {
            var parts = new List<string>();
            if (DesktopProcessCount > 0) parts.Add("ChatGPT/Codex ×" + DesktopProcessCount);
            if (CodexProcessCount > 0) parts.Add("Codex CLI ×" + CodexProcessCount);
            if (LauncherProcessCount > 0) parts.Add(I18n.T("Launcher ×", "启动器 ×") + LauncherProcessCount);
            return parts.Count == 0 ? I18n.T("No client processes running", "无相关进程运行") : String.Join(" · ", parts);
        }
    }
}

internal sealed class DesktopLaunchResult
{
    public bool ConfirmedRunning;
    public string HookNotice;
}

internal sealed class AppxPackageInfo
{
    public string RootFolder;
    public string PackageFamilyName;
    public string DesktopExePath;
    public string CliExePath;
}

internal sealed class CodexLocal
{
    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    private const int SW_RESTORE = 9;
    private const int SW_SHOW = 5;

    private readonly AccountVault vault;
    private readonly SettingsStore settings;
    private readonly string home;
    private readonly int currentSessionId;

    public CodexLocal(AccountVault accountVault, SettingsStore settingsStore)
    {
        vault = accountVault;
        settings = settingsStore;
        home = Path.GetDirectoryName(vault.ActivePath);
        using (var self = Process.GetCurrentProcess())
            currentSessionId = self.SessionId;
    }

    public ClientStatus GetClientStatus()
    {
        string customLauncherName = null;
        string launcherPath = settings.Current.CustomLauncherPath;
        if (!String.IsNullOrWhiteSpace(launcherPath)
            && String.Equals(Path.GetExtension(launcherPath.Trim()), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            customLauncherName = Path.GetFileNameWithoutExtension(launcherPath.Trim());
        }

        var chatgpt = Process.GetProcessesByName("ChatGPT");
        var codexAll = Process.GetProcessesByName("codex");
        var launcher = String.IsNullOrWhiteSpace(customLauncherName)
            ? new Process[0]
            : Process.GetProcessesByName(customLauncherName);
        try
        {
            int windows = 0;
            int desktopCount = 0;
            int verifiedDesktopCount = 0;
            int cliCount = 0;
            int launcherCount = 0;

            foreach (var p in chatgpt)
            {
                if (!IsInCurrentSession(p)) continue;
                desktopCount++;
                if (IsVerifiedDesktopProcess(p))
                {
                    verifiedDesktopCount++;
                    if (HasVisibleWindow(p)) windows++;
                }
            }

            foreach (var p in codexAll)
            {
                if (!IsInCurrentSession(p)) continue;
                if (IsVerifiedDesktopProcess(p))
                {
                    desktopCount++;
                    verifiedDesktopCount++;
                    if (HasVisibleWindow(p)) windows++;
                }
                else
                {
                    cliCount++;
                }
            }

            foreach (var p in launcher)
            {
                if (IsInCurrentSession(p)) launcherCount++;
            }

            var status = new ClientStatus
            {
                DesktopWindowCount = windows,
                DesktopProcessCount = desktopCount,
                VerifiedDesktopCount = verifiedDesktopCount,
                CodexProcessCount = cliCount,
                LauncherProcessCount = launcherCount
            };

            if (launcherCount > 0) status.State = ClientState.LauncherBusy;
            else if (windows > 0) status.State = ClientState.DesktopOpen;
            else if (desktopCount > 0) status.State = ClientState.DesktopBackground;
            else if (cliCount > 0) status.State = ClientState.ExternalCodexOnly;
            else status.State = ClientState.Idle;
            return status;
        }
        finally
        {
            foreach (var p in chatgpt) p.Dispose();
            foreach (var p in codexAll) p.Dispose();
            foreach (var p in launcher) p.Dispose();
        }
    }

    public bool IsRunning()
    {
        return GetClientStatus().IsRunning;
    }

    public void AssertIdle()
    {
        var status = GetClientStatus();
        if (!status.IsRunning) return;
        if (status.State == ClientState.LauncherBusy)
        {
            throw new SwitchError(I18n.T(
                "Custom launcher is currently running. Please wait until it finishes.",
                "自定义启动器正在运行，请稍候完成再操作。"));
        }
        if (status.State == ClientState.DesktopBackground)
        {
            throw new SwitchError(I18n.F(
                "ChatGPT / Codex is still running in the background or tray ({0}). Please close it before switching.",
                "检测到 ChatGPT 仍在后台或托盘驻留（{0}），请先结束后台进程再切换。", status.DetailText));
        }
        if (status.State == ClientState.ExternalCodexOnly)
        {
            throw new SwitchError(I18n.F(
                "Standalone Codex CLI or IDE session is still running ({0}). Please exit it before switching.",
                "检测到独立 Codex CLI 或 IDE 会话仍在运行（{0}），请先退出相关终端或 IDE 后再切换。", status.DetailText));
        }
        throw new SwitchError(I18n.F(
            "ChatGPT desktop client is running ({0}). Please save your work and exit before switching.",
            "ChatGPT 客户端正在运行（{0}）。请保存工作并退出客户端后再切换。", status.DetailText));
    }

    public bool BringDesktopToFront()
    {
        var candidates = GetVerifiedDesktopProcesses();
        try
        {
            foreach (var p in candidates)
            {
                IntPtr handle = GetMainWindowHandleSafe(p);
                if (handle == IntPtr.Zero) continue;
                ShowWindowAsync(handle, IsIconic(handle) ? SW_RESTORE : SW_SHOW);
                SetForegroundWindow(handle);
                return true;
            }
            return false;
        }
        finally
        {
            foreach (var p in candidates) p.Dispose();
        }
    }

    public async Task<ClientStatus> CloseDesktopGracefullyAsync(CancellationToken token)
    {
        var targets = GetVerifiedDesktopProcesses();
        try
        {
            foreach (var p in targets)
            {
                try
                {
                    if (GetMainWindowHandleSafe(p) != IntPtr.Zero)
                        p.CloseMainWindow();
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        finally
        {
            foreach (var p in targets) p.Dispose();
        }

        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 5000)
        {
            token.ThrowIfCancellationRequested();
            var status = GetClientStatus();
            if (!status.IsRunning) return status;
            await Task.Delay(200, token);
        }
        return GetClientStatus();
    }

    public async Task<ClientStatus> TerminateDesktopProcessesAsync(CancellationToken token)
    {
        var targets = GetVerifiedDesktopProcesses();
        try
        {
            foreach (var p in targets)
            {
                try
                {
                    if (!p.HasExited && IsVerifiedDesktopProcess(p))
                        p.Kill();
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        finally
        {
            foreach (var p in targets) p.Dispose();
        }

        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 4000)
        {
            token.ThrowIfCancellationRequested();
            var status = GetClientStatus();
            if (!status.IsRunning) return status;
            await Task.Delay(200, token);
        }
        return GetClientStatus();
    }

    private List<Process> GetVerifiedDesktopProcesses()
    {
        var list = new List<Process>();
        foreach (var p in Process.GetProcessesByName("ChatGPT"))
        {
            if (IsInCurrentSession(p) && IsVerifiedDesktopProcess(p)) list.Add(p);
            else p.Dispose();
        }
        foreach (var p in Process.GetProcessesByName("codex"))
        {
            if (IsInCurrentSession(p) && IsVerifiedDesktopProcess(p)) list.Add(p);
            else p.Dispose();
        }
        return list;
    }

    private bool IsInCurrentSession(Process p)
    {
        try { return p.SessionId == currentSessionId; }
        catch { return false; }
    }

    private bool IsVerifiedDesktopProcess(Process p)
    {
        try
        {
            if (p.SessionId != currentSessionId) return false;
            string file = p.MainModule == null ? null : p.MainModule.FileName;
            if (String.IsNullOrEmpty(file)) return false;
            string full = Path.GetFullPath(file);

            string configured = settings.Current.ClientExecutablePath;
            if (!String.IsNullOrWhiteSpace(configured) && File.Exists(configured)
                && String.Equals(full, Path.GetFullPath(configured), StringComparison.OrdinalIgnoreCase))
                return true;

            string detected = TryAutoDetectDesktopPath();
            if (!String.IsNullOrEmpty(detected)
                && String.Equals(full, Path.GetFullPath(detected), StringComparison.OrdinalIgnoreCase))
                return true;

            return full.EndsWith(@"\app\ChatGPT.exe", StringComparison.OrdinalIgnoreCase)
                || full.EndsWith(@"\app\Codex.exe", StringComparison.OrdinalIgnoreCase)
                || full.EndsWith(@"\Programs\ChatGPT\ChatGPT.exe", StringComparison.OrdinalIgnoreCase)
                || full.EndsWith(@"\Programs\Codex\Codex.exe", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static IntPtr GetMainWindowHandleSafe(Process process)
    {
        try { return process.MainWindowHandle; }
        catch (InvalidOperationException) { return IntPtr.Zero; }
        catch (System.ComponentModel.Win32Exception) { return IntPtr.Zero; }
    }

    private static bool HasVisibleWindow(Process process)
    {
        return GetMainWindowHandleSafe(process) != IntPtr.Zero;
    }

    public void CheckStorageMode()
    {
        string path = Path.Combine(home, "config.toml");
        SecurityPrimitives.RejectReparse(path);
        if (!File.Exists(path)) return;
        if (File.ReadLines(path).Any(line => Regex.IsMatch(line,
            @"^\s*cli_auth_credentials_store\s*=\s*[""'](?:auto|keyring|ephemeral)[""']")))
        {
            throw new SwitchError(I18n.T(
                "Codex is configured to use keyring or ephemeral storage. This switcher supports default file auth (~/.codex/auth.json).",
                "当前 Codex 配置了系统凭据库或临时登录模式。本切换器仅支持默认文件登录（~/.codex/auth.json）。"));
        }
    }

    public string TryAutoDetectCliPath()
    {
        // 1. %LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe
        try
        {
            string runtime = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OpenAI", "Codex", "bin");
            if (Directory.Exists(runtime) && (File.GetAttributes(runtime) & FileAttributes.ReparsePoint) == 0)
            {
                var executables = new DirectoryInfo(runtime).EnumerateDirectories()
                    .Where(d => Regex.IsMatch(d.Name, @"\A[a-f0-9]{8,64}\z", RegexOptions.IgnoreCase))
                    .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0)
                    .Select(d => new FileInfo(Path.Combine(d.FullName, "codex.exe")))
                    .Where(f => f.Exists && (f.Attributes & FileAttributes.ReparsePoint) == 0)
                    .OrderByDescending(f => f.LastWriteTimeUtc);
                foreach (FileInfo exe in executables)
                    return exe.FullName;
            }
        }
        catch { }

        // 2. Microsoft Store OpenAI.Codex package app\resources\codex.exe
        var appx = FindBestOpenAICodexAppx();
        if (appx != null && !String.IsNullOrEmpty(appx.CliExePath))
            return appx.CliExePath;

        return null;
    }

    public string TryFindPathCliHintOnly()
    {
        string trusted = TryAutoDetectCliPath();
        if (!String.IsNullOrEmpty(trusted)) return trusted;
        try
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string rawDir in pathEnv.Split(Path.PathSeparator))
            {
                string dir = (rawDir ?? "").Trim().Trim('"');
                if (String.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                string full = Path.Combine(dir, "codex.exe");
                if (File.Exists(full))
                    return I18n.T("Found on PATH (select explicitly to trust): ", "在 PATH 发现（需手动指定以信任）：") + full;
            }
        }
        catch { }
        return null;
    }

    public string TryAutoDetectDesktopPath()
    {
        var appx = FindBestOpenAICodexAppx();
        if (appx != null && !String.IsNullOrEmpty(appx.DesktopExePath))
            return appx.DesktopExePath;

        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates = new[]
        {
            Path.Combine(localApp, @"Programs\ChatGPT\ChatGPT.exe"),
            Path.Combine(localApp, @"Programs\Codex\Codex.exe")
        };
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate) && (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) == 0)
                return candidate;
        }
        return null;
    }

    private static AppxPackageInfo FindBestOpenAICodexAppx()
    {
        var found = new List<AppxPackageInfo>();
        try
        {
            const string regPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            using (var key = Registry.CurrentUser.OpenSubKey(regPath))
            {
                if (key == null) return null;
                foreach (string subName in key.GetSubKeyNames())
                {
                    if (!subName.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase)) continue;
                    using (var sub = key.OpenSubKey(subName))
                    {
                        if (sub == null) continue;
                        string folder = sub.GetValue("PackageRootFolder") as string;
                        if (String.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;

                        string chatgpt = Path.Combine(folder, @"app\ChatGPT.exe");
                        string codexDesktop = Path.Combine(folder, @"app\Codex.exe");
                        string cli = Path.Combine(folder, @"app\resources\codex.exe");
                        string desktop = File.Exists(chatgpt) ? chatgpt : (File.Exists(codexDesktop) ? codexDesktop : null);
                        string cliHit = File.Exists(cli) ? cli : null;
                        if (desktop == null && cliHit == null) continue;

                        // PackageFullName format: <Name>_<Version>_<Arch>_<ResourceId>_<PublisherId>
                        string pfn = DerivePackageFamilyName(subName);
                        found.Add(new AppxPackageInfo
                        {
                            RootFolder = folder,
                            PackageFamilyName = pfn,
                            DesktopExePath = desktop,
                            CliExePath = cliHit
                        });
                    }
                }
            }
        }
        catch { }

        if (found.Count == 0) return null;
        return found.OrderByDescending(p => !String.IsNullOrEmpty(p.DesktopExePath) && !String.IsNullOrEmpty(p.CliExePath))
            .ThenByDescending(p => Directory.GetLastWriteTimeUtc(p.RootFolder))
            .First();
    }

    private static string DerivePackageFamilyName(string packageFullName)
    {
        if (String.IsNullOrEmpty(packageFullName)) return null;
        string[] parts = packageFullName.Split('_');
        if (parts.Length < 2) return null;
        string name = parts[0];
        string pubId = parts[parts.Length - 1];
        if (!Regex.IsMatch(pubId, @"\A[a-z0-9]{13}\z", RegexOptions.IgnoreCase)) return null;
        return name + "_" + pubId;
    }

    public string ResolveCliPath()
    {
        settings.EnsureLoadedClean();
        string configured = settings.Current.CliExecutablePath;
        if (!String.IsNullOrWhiteSpace(configured))
        {
            if (!Path.IsPathRooted(configured))
            {
                throw new SwitchError(I18n.T(
                    "Configured Codex CLI path must be an absolute path.",
                    "设置中指定的 Codex CLI 路径必须为完整绝对路径。"));
            }
            SecurityPrimitives.RejectReparse(configured);
            if (!File.Exists(configured))
            {
                throw new SwitchError(I18n.T(
                    "Configured Codex CLI executable does not exist.",
                    "设置中指定的 Codex CLI 路径不存在。"));
            }
            return configured;
        }

        string detected = TryAutoDetectCliPath();
        if (!String.IsNullOrEmpty(detected))
        {
            SecurityPrimitives.RejectReparse(detected);
            return detected;
        }

        throw new SwitchError(I18n.T(
            "Could not auto-detect an official codex.exe install. Open ChatGPT/Codex once, or explicitly select codex.exe in Settings.",
            "未自动检测到官方 codex.exe。请先打开一次 ChatGPT/Codex 客户端，或在「设置」中手动指定 codex.exe 路径。"));
    }

    public void EnsureLaunchTargetAvailable()
    {
        settings.EnsureLoadedClean();
        string customLauncher = settings.Current.CustomLauncherPath;
        if (!String.IsNullOrWhiteSpace(customLauncher))
        {
            DetachedLauncher.BuildVerifiedScriptOrExeStartInfo(customLauncher, settings.Current.CustomLauncherArgs, true);
            return;
        }

        string configuredClient = settings.Current.ClientExecutablePath;
        if (!String.IsNullOrWhiteSpace(configuredClient))
        {
            SecurityPrimitives.RejectReparse(configuredClient);
            if (!File.Exists(configuredClient))
            {
                throw new SwitchError(I18n.T(
                    "Configured ChatGPT/Codex client executable was not found.",
                    "找不到设置中指定的 ChatGPT/Codex 客户端路径。"));
            }
            return;
        }

        string detected = TryAutoDetectDesktopPath();
        var appx = FindBestOpenAICodexAppx();
        if (String.IsNullOrEmpty(detected) && (appx == null || String.IsNullOrEmpty(appx.PackageFamilyName)))
        {
            throw new SwitchError(I18n.T(
                "Could not auto-detect ChatGPT / Codex Desktop. Configure the client path or custom launcher in Settings.",
                "未能自动探测到 ChatGPT / Codex 客户端，请在「设置」中指定客户端路径或自定义启动器。"));
        }
        if (!String.IsNullOrEmpty(detected))
            SecurityPrimitives.RejectReparse(detected);
    }

    private void SetupHome(string temporary, bool querying)
    {
        var config = new List<string>
        {
            querying ? "cli_auth_credentials_store = \"ephemeral\"" : "cli_auth_credentials_store = \"file\""
        };
        string original = Path.Combine(home, "config.toml");
        SecurityPrimitives.RejectReparse(original);
        if (File.Exists(original))
        {
            config.AddRange(File.ReadLines(original).Where(line =>
                Regex.IsMatch(line, @"^\s*forced_(login_method|chatgpt_workspace_id)\s*=")));
        }
        config.Add("[features]");
        config.Add("plugins = false");
        config.Add("remote_plugin = false");
        config.Add("apps = false");
        SecurityPrimitives.WriteAtomicBytes(Path.Combine(temporary, "config.toml"),
            Encoding.UTF8.GetBytes(String.Join("\n", config) + "\n"), true);
    }

    internal ProcessStartInfo BuildCliStartInfo(string temporary, string args)
    {
        var start = new ProcessStartInfo(ResolveCliPath(), args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = temporary,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.EnvironmentVariables["CODEX_HOME"] = temporary;
        settings.ApplyProxyEnvironment(start, true);
        foreach (string key in new[] { "OPENAI_API_KEY", "CODEX_ACCESS_TOKEN", "OPENAI_BASE_URL", "CODEX_API_BASE_URL" })
            start.EnvironmentVariables.Remove(key);
        return start;
    }

    public async Task<byte[]> AddViaBrowser(CancellationToken token)
    {
        settings.EnsureLoadedClean();
        CheckStorageMode();
        string temporary = vault.CreateWorkDirectory();
        try
        {
            SetupHome(temporary, false);
            using (var process = Process.Start(BuildCliStartInfo(temporary, "login")))
            {
                try
                {
                    process.OutputDataReceived += (sender, args) => { };
                    process.ErrorDataReceived += (sender, args) => { };
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    await Wait(process, TimeSpan.FromMinutes(5), token);
                    if (process.ExitCode != 0)
                    {
                        throw new SwitchError(I18n.T(
                            "Official browser sign-in did not complete. Please verify your browser opened and try again.",
                            "官方浏览器登录未完成。请检查浏览器是否正常打开并完成授权。"));
                    }
                    return AccountVault.ReadAuth(Path.Combine(temporary, "auth.json"));
                }
                finally { StopOwnedProcess(process); }
            }
        }
        finally { CleanTemporary(temporary); }
    }

    public async Task<DesktopLaunchResult> StartDesktop(CancellationToken token)
    {
        EnsureLaunchTargetAvailable();
        CheckStorageMode();
        AssertIdle();

        bool confirmed = false;
        string customLauncher = settings.Current.CustomLauncherPath;
        if (!String.IsNullOrWhiteSpace(customLauncher))
        {
            await LaunchViaCustomLauncherAsync(customLauncher, settings.Current.CustomLauncherArgs, token);
            confirmed = IsRunning();
        }
        else
        {
            string exePath = !String.IsNullOrWhiteSpace(settings.Current.ClientExecutablePath)
                ? settings.Current.ClientExecutablePath
                : TryAutoDetectDesktopPath();

            bool launchedDirect = false;
            if (!String.IsNullOrEmpty(exePath))
            {
                SecurityPrimitives.RejectReparse(exePath);
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(exePath)
                };
                settings.ApplyProxyEnvironment(psi, false);
                if (settings.EffectiveProxyMode == ProxyMode.None)
                {
                    psi.Arguments = "--no-proxy-server";
                }
                else if (settings.EffectiveProxyMode == ProxyMode.Custom)
                {
                    string customProxy = settings.GetValidatedCustomProxyOrThrow();
                    psi.Arguments = "--proxy-server=" + customProxy + " --proxy-bypass-list=\"localhost;127.0.0.1;[::1]\"";
                }

                try
                {
                    DetachedLauncher.Start(psi);
                    launchedDirect = true;
                }
                catch (SwitchError ex)
                {
                    // Microsoft Store WindowsApps folder may reject direct execution with Win32 error 5 (Access Denied)
                    bool accessDenied = ex.Message.Contains(" 5)") || ex.Message.Contains(" 5）");
                    if (!accessDenied || !String.IsNullOrWhiteSpace(settings.Current.ClientExecutablePath))
                        throw;
                }
            }

            if (!launchedDirect)
            {
                if (settings.EffectiveProxyMode == ProxyMode.Custom)
                {
                    throw new SwitchError(I18n.T(
                        "Windows blocked direct launch inside WindowsApps, and Store AppsFolder activation cannot inject a custom proxy. Configure a Custom Launcher or switch proxy mode to Direct/System in Settings.",
                        "系统限制直接运行 WindowsApps 内的程序，且商店应用激活入口无法注入自定义代理参数。请在「设置」中配置自定义启动器，或改用直连/系统代理模式。"));
                }
                var appx = FindBestOpenAICodexAppx();
                if (appx == null || String.IsNullOrEmpty(appx.PackageFamilyName))
                {
                    throw new SwitchError(I18n.T(
                        "Failed to launch ChatGPT / Codex Desktop. Configure the client executable or custom launcher in Settings.",
                        "无法启动 ChatGPT / Codex 客户端，请在「设置」中手动指定客户端路径或自定义启动器。"));
                }
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                Process.Start(new ProcessStartInfo
                {
                    FileName = explorer,
                    Arguments = "shell:AppsFolder\\" + appx.PackageFamilyName + "!App",
                    UseShellExecute = false
                });
            }

            var settle = Stopwatch.StartNew();
            while (settle.ElapsedMilliseconds < 4500)
            {
                if (IsRunning()) { confirmed = true; break; }
                await Task.Delay(200, token);
            }
        }

        string hookNotice = DetachedLauncher.TryRunPostLaunchHook(
            settings.Current.PostLaunchCommand,
            settings.Current.PostLaunchArgs);
        return new DesktopLaunchResult { ConfirmedRunning = confirmed, HookNotice = hookNotice };
    }

    private async Task LaunchViaCustomLauncherAsync(string launcherPath, string extraArgs, CancellationToken token)
    {
        var psi = DetachedLauncher.BuildVerifiedScriptOrExeStartInfo(launcherPath, extraArgs, true);
        settings.ApplyProxyEnvironment(psi, true);

        using (var process = Process.Start(psi))
        {
            await Wait(process, TimeSpan.FromSeconds(60), token);
            if (process.ExitCode != 0)
            {
                throw new SwitchError(I18n.F(
                    "Custom launcher exited with error code {0}.",
                    "自定义启动器返回异常退出码 {0}。", process.ExitCode));
            }
            var settle = Stopwatch.StartNew();
            while (settle.ElapsedMilliseconds < 2500)
            {
                if (IsRunning()) return;
                await Task.Delay(200, token);
            }
            if (!IsRunning())
            {
                throw new SwitchError(I18n.T(
                    "Custom launcher finished, but no ChatGPT/Codex process was detected.",
                    "自定义启动器运行完毕，但未检测到 ChatGPT/Codex 进程。"));
            }
        }
    }

    public async Task<QuotaSnapshot> ReadQuotaSnapshot(byte[] auth, CancellationToken token)
    {
        settings.EnsureLoadedClean();
        CheckStorageMode();
        Account account = Account.Parse(auth);
        string temporary = vault.CreateWorkDirectory();
        try
        {
            SetupHome(temporary, true);
            var info = BuildCliStartInfo(temporary, "app-server --listen stdio://");
            info.RedirectStandardInput = true;
            using (var process = Process.Start(info))
            {
                try
                {
                    process.ErrorDataReceived += (sender, args) => { };
                    process.BeginErrorReadLine();
                    var rpc = new QuotaRpc(process, token);
                    await rpc.Call(1, "initialize", new
                    {
                        clientInfo = new { name = "ai_account_switcher_chatgpt", version = "1.0.0" },
                        capabilities = new { experimentalApi = true }
                    });
                    await rpc.Send(new { method = "initialized", @params = new { } });
                    var login = new Dictionary<string, object>
                    {
                        { "type", "chatgptAuthTokens" },
                        { "accessToken", Account.Value(Account.Tokens(auth), "access_token") },
                        { "chatgptAccountId", account.AccountId }
                    };
                    if (!String.IsNullOrEmpty(account.Plan)) login["chatgptPlanType"] = account.Plan;
                    await rpc.Call(2, "account/login/start", login);
                    var identity = await rpc.Call(3, "account/read", new { refreshToken = false });
                    QuotaRpc.CheckIdentity(account, identity);
                    var rateResult = await rpc.Call(4, "account/rateLimits/read", new { });
                    return QuotaRpc.ParseVerifiedSnapshot(account, rateResult);
                }
                finally
                {
                    try { process.StandardInput.Close(); }
                    catch (IOException) { }
                    finally { StopOwnedProcess(process); }
                }
            }
        }
        finally { CleanTemporary(temporary); }
    }

    private void CleanTemporary(string path)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try { vault.RemoveWorkDirectory(path); return; }
            catch (IOException) { Thread.Sleep(200); }
            catch (UnauthorizedAccessException) { Thread.Sleep(200); }
        }
        throw new SwitchError(I18n.T(
            "Temporary sign-in directory could not be deleted yet; it remains inside the private vault folder.",
            "本次临时登录目录未能立即清理，仍位于本机受限目录内。"));
    }

    private static async Task Wait(Process process, TimeSpan timeout, CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        while (!process.HasExited)
        {
            token.ThrowIfCancellationRequested();
            if (timer.Elapsed >= timeout)
            {
                throw new SwitchError(I18n.T(
                    "Operation timed out. Please check the client or browser login page.",
                    "操作超时，请检查客户端或官方登录页。"));
            }
            await Task.Delay(200, token);
        }
        token.ThrowIfCancellationRequested();
    }

    private static void StopOwnedProcess(Process process)
    {
        if (process.HasExited) return;
        if (process.WaitForExit(700)) return;
        try { process.Kill(); }
        catch (InvalidOperationException) { if (!process.HasExited) throw; }
        if (!process.WaitForExit(3000))
        {
            throw new SwitchError(I18n.T(
                "Temporary helper process is still exiting; please retry in a moment.",
                "切换器启动的临时进程仍在退出，请稍后再试。"));
        }
    }
}

internal sealed class QuotaRpc
{
    private readonly Process process;
    private readonly CancellationToken token;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();

    public QuotaRpc(Process child, CancellationToken cancellation)
    {
        process = child;
        token = cancellation;
    }

    public async Task Send(object payload)
    {
        token.ThrowIfCancellationRequested();
        await process.StandardInput.WriteLineAsync(serializer.Serialize(payload));
        await process.StandardInput.FlushAsync();
    }

    public async Task<Dictionary<string, object>> Call(int id, string method, object parameters)
    {
        await Send(new { id = id, method = method, @params = parameters });
        while (clock.ElapsedMilliseconds < 40000)
        {
            int remaining = (int)Math.Max(1, 40000 - clock.ElapsedMilliseconds);
            Task<string> receive = process.StandardOutput.ReadLineAsync();
            if (await Task.WhenAny(receive, Task.Delay(remaining, token)) != receive) break;
            string line = await receive;
            if (line == null)
                throw new SwitchError(I18n.T("Codex quota service exited unexpectedly.", "Codex 额度服务提前退出。"));
            var message = Account.Json(line);
            if (Account.Value(message, "method") == "account/chatgptAuthTokens/refresh")
            {
                throw new SwitchError(I18n.T(
                    "Access token needs refresh: switch to this account and launch ChatGPT once (or sign in again).",
                    "该账号访问令牌需续期：切换到该账号启动一次 ChatGPT（或重新登录）后即可查询额度。"));
            }
            object messageId;
            if (!message.TryGetValue("id", out messageId) || Convert.ToString(messageId, CultureInfo.InvariantCulture) != id.ToString())
                continue;
            var data = Account.Dictionary(message, "result");
            if (data == null)
            {
                throw new SwitchError(I18n.T(
                    "Quota service returned an error. Check your network/proxy settings or sign in again.",
                    "额度服务未成功返回，请检查网络/代理设置或重新登录后重试。"));
            }
            return data;
        }
        token.ThrowIfCancellationRequested();
        throw new SwitchError(I18n.T(
            "Quota request timed out. Check your network or proxy settings.",
            "查询额度超时，请检查网络连接或代理设置。"));
    }

    public static void CheckIdentity(Account expected, Dictionary<string, object> identity)
    {
        var account = Account.Dictionary(identity, "account");
        if (!String.Equals(Account.Value(account, "email"), expected.Email, StringComparison.OrdinalIgnoreCase))
        {
            throw new SwitchError(I18n.T(
                "Returned account email did not match the selected account; quota discarded.",
                "额度服务返回的账号身份不匹配，未显示额度。"));
        }
        var routing = Account.Dictionary(identity, "workspaceRouting");
        string workspace = Account.Value(routing, "chatgptAccountId");
        if (!String.IsNullOrWhiteSpace(workspace) && !SameWorkspace(expected, workspace))
        {
            throw new SwitchError(I18n.T(
                "Returned workspace routing did not match the selected workspace; quota discarded.",
                "登录服务返回的工作区与所选工作区不符，未查询额度。"));
        }
    }

    public static QuotaSnapshot ParseVerifiedSnapshot(Account expected, Dictionary<string, object> result)
    {
        string workspace = Account.Value(result, "accountId");
        if (String.IsNullOrWhiteSpace(workspace))
        {
            throw new SwitchError(I18n.T(
                "Quota response omitted workspace accountId; refused to display unverified quota.",
                "额度服务未返回工作区标识，无法核实额度归属。"));
        }
        if (!SameWorkspace(expected, workspace))
        {
            throw new SwitchError(I18n.T(
                "Quota response belonged to a different workspace; refused to display.",
                "额度服务返回了另一个工作区，未显示额度。"));
        }
        return ParseSnapshot(result);
    }

    private static bool SameWorkspace(Account expected, string workspace)
    {
        return String.Equals(expected.AccountId, workspace, StringComparison.OrdinalIgnoreCase);
    }

    public static QuotaSnapshot ParseSnapshot(Dictionary<string, object> result)
    {
        var snapshot = new QuotaSnapshot { FetchedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        var bucket = Account.Dictionary(Account.Dictionary(result, "rateLimitsByLimitId"), "codex")
            ?? Account.Dictionary(result, "rateLimits");
        if (bucket == null)
        {
            snapshot.Note = I18n.T("No Codex quota data returned.", "服务未返回 Codex 额度。");
            return snapshot;
        }

        snapshot.Primary = ParseWindow(Account.Dictionary(bucket, "primary"));
        snapshot.Secondary = ParseWindow(Account.Dictionary(bucket, "secondary"));
        if (!snapshot.HasWindows)
            snapshot.Note = I18n.T("No quota windows returned.", "服务未返回额度窗口。");
        return snapshot;
    }

    private static QuotaWindowInfo ParseWindow(Dictionary<string, object> window)
    {
        object used, duration, reset;
        if (window == null || !window.TryGetValue("usedPercent", out used) || used == null) return null;
        double percent;
        if (!Double.TryParse(Convert.ToString(used, CultureInfo.InvariantCulture), NumberStyles.Float,
            CultureInfo.InvariantCulture, out percent) || Double.IsNaN(percent) || percent < 0 || percent > 100) return null;
        int minutes = 0;
        if (window.TryGetValue("windowDurationMins", out duration))
            Int32.TryParse(Convert.ToString(duration, CultureInfo.InvariantCulture), out minutes);
        long unixTime;
        long? resetUnix = null;
        if (window.TryGetValue("resetsAt", out reset)
            && Int64.TryParse(Convert.ToString(reset, CultureInfo.InvariantCulture), out unixTime)
            && unixTime > 0 && unixTime <= 253402300799)
            resetUnix = unixTime;
        return new QuotaWindowInfo
        {
            Label = minutes == 10080 ? "Weekly" : (minutes > 0 && minutes % 60 == 0 ? (minutes / 60) + "h" : "Quota"),
            RemainingPercent = Math.Max(0, Math.Min(100, Math.Round(100 - percent, 1))),
            WindowMinutes = minutes,
            ResetsAtUnix = resetUnix
        };
    }

    public static string FormatSnapshot(QuotaSnapshot snapshot)
    {
        if (snapshot == null) return I18n.T("No quota windows returned.", "服务未返回额度窗口。");
        var rows = new List<string>();
        foreach (var w in new[] { snapshot.Primary, snapshot.Secondary })
        {
            if (w == null) continue;
            string refresh = w.ResetsAtUnix.HasValue ? "  ·  " + w.FormatResetTime() : "";
            rows.Add(w.DisplayLabel + " " + w.RemainingPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%" + refresh);
        }
        return rows.Count == 0
            ? (snapshot.Note ?? I18n.T("No quota windows returned.", "服务未返回额度窗口。"))
            : String.Join(Environment.NewLine, rows);
    }
}
