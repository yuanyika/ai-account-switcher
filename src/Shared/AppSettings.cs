using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

internal enum ProxyMode
{
    None,
    System,
    Custom
}

internal sealed class SwitcherSettings
{
    public string Language { get; set; }
    public string ProxyMode { get; set; }
    public string CustomProxyUrl { get; set; }
    public string ClientExecutablePath { get; set; }
    public string CliExecutablePath { get; set; }
    public string CustomLauncherPath { get; set; }
    public string CustomLauncherArgs { get; set; }
    public string PostLaunchCommand { get; set; }
    public string PostLaunchArgs { get; set; }

    public SwitcherSettings Clone()
    {
        return new SwitcherSettings
        {
            Language = Language,
            ProxyMode = ProxyMode,
            CustomProxyUrl = CustomProxyUrl,
            ClientExecutablePath = ClientExecutablePath,
            CliExecutablePath = CliExecutablePath,
            CustomLauncherPath = CustomLauncherPath,
            CustomLauncherArgs = CustomLauncherArgs,
            PostLaunchCommand = PostLaunchCommand,
            PostLaunchArgs = PostLaunchArgs
        };
    }

    public static SwitcherSettings CreateDefault()
    {
        return new SwitcherSettings
        {
            Language = "auto",
            ProxyMode = "none",
            CustomProxyUrl = "",
            ClientExecutablePath = "",
            CliExecutablePath = "",
            CustomLauncherPath = "",
            CustomLauncherArgs = "",
            PostLaunchCommand = "",
            PostLaunchArgs = ""
        };
    }
}

internal sealed class SettingsStore
{
    private const int MaxSettingsBytes = 64 * 1024;
    private readonly string dataRoot;
    private readonly string settingsPath;
    private SwitcherSettings current;
    private string loadError;

    public SettingsStore(string rootDirectory)
    {
        dataRoot = Path.GetFullPath(rootDirectory);
        settingsPath = Path.Combine(dataRoot, "settings.json");
        Reload();
    }

    public string SettingsPath { get { return settingsPath; } }
    public SwitcherSettings Current { get { return current; } }
    public string LoadError { get { return loadError; } }
    public bool HasLoadError { get { return !String.IsNullOrEmpty(loadError); } }

    public ProxyMode EffectiveProxyMode
    {
        get { return ParseProxyMode(current.ProxyMode); }
    }

    public void EnsureLoadedClean()
    {
        if (HasLoadError)
            throw new SwitchError(loadError);
    }

    public static ProxyMode ParseProxyMode(string raw)
    {
        string norm = (raw ?? "").Trim().ToLowerInvariant();
        if (norm == "system") return ProxyMode.System;
        if (norm == "custom") return ProxyMode.Custom;
        return ProxyMode.None;
    }

    public static string ProxyModeToConfigValue(ProxyMode mode)
    {
        if (mode == ProxyMode.System) return "system";
        if (mode == ProxyMode.Custom) return "custom";
        return "none";
    }

    /// <summary>
    /// Validates a custom proxy URL strictly: http:// or https:// only, valid host & port,
    /// NO embedded username/password (UserInfo), NO query/fragment/path, and NO metacharacters.
    /// Error messages never echo the raw user input.
    /// </summary>
    public static bool ValidateProxyUrl(string raw, out string normalized, out string error)
    {
        normalized = "";
        error = null;
        string trimmed = (raw ?? "").Trim();
        if (trimmed.Length == 0)
        {
            error = I18n.T(
                "Please enter an HTTP/HTTPS proxy URL (for example, http://127.0.0.1:7890).",
                "请填写 HTTP/HTTPS 代理地址（例如 http://127.0.0.1:7890）。");
            return false;
        }
        if (trimmed.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '"', '\'', ';', '&', '|', '`', '$' }) >= 0)
        {
            error = I18n.T(
                "Proxy URL contains unsupported whitespace or special characters.",
                "代理地址包含不允许的空格或特殊字符。");
            return false;
        }
        Uri uri;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri))
        {
            error = I18n.T(
                "Invalid proxy URL format. Use http://host:port or https://host:port.",
                "代理地址格式无效，请使用 http://host:port 或 https://host:port。");
            return false;
        }
        if (!String.IsNullOrEmpty(uri.UserInfo))
        {
            error = I18n.T(
                "Embedded proxy credentials (user:pass@) are not allowed for security reasons.",
                "出于安全原因，禁止在代理地址中嵌入用户名和密码（user:pass@）。");
            return false;
        }
        string scheme = (uri.Scheme ?? "").ToLowerInvariant();
        if (scheme != "http" && scheme != "https")
        {
            error = I18n.T(
                "Only http:// and https:// proxy URLs are supported across all clients.",
                "仅支持 http:// 与 https:// 代理协议（全端一致兼容）。");
            return false;
        }
        if (!String.IsNullOrEmpty(uri.Query) || !String.IsNullOrEmpty(uri.Fragment)
            || (!String.IsNullOrEmpty(uri.AbsolutePath) && uri.AbsolutePath != "/"))
        {
            error = I18n.T(
                "Proxy URL must contain only scheme, host, and port (no path or query string).",
                "代理地址只能包含协议、主机和端口，不能附带路径或查询参数。");
            return false;
        }
        if (String.IsNullOrWhiteSpace(uri.Host) || uri.Port < 1 || uri.Port > 65535)
        {
            error = I18n.T(
                "Proxy URL must specify a valid host and port (1–65535).",
                "代理地址必须包含有效的主机名与端口（1–65535）。");
            return false;
        }
        string host = uri.HostNameType == UriHostNameType.IPv6 ? "[" + uri.Host.Trim('[', ']') + "]" : uri.Host;
        normalized = scheme + "://" + host + ":" + uri.Port;
        return true;
    }

    public string GetValidatedCustomProxyOrThrow()
    {
        EnsureLoadedClean();
        if (EffectiveProxyMode != ProxyMode.Custom) return null;
        string normalized, err;
        if (!ValidateProxyUrl(current.CustomProxyUrl, out normalized, out err))
            throw new SwitchError(err);
        return normalized;
    }

    public static string TryResolveWindowsSystemProxy(string targetUrl)
    {
        try
        {
            var target = new Uri(targetUrl);
            var sysProxy = WebRequest.GetSystemWebProxy();
            if (sysProxy == null || sysProxy.IsBypassed(target)) return null;
            Uri proxyUri = sysProxy.GetProxy(target);
            if (proxyUri == null || Uri.Compare(proxyUri, target, UriComponents.AbsoluteUri, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0)
                return null;
            string normalized, err;
            return ValidateProxyUrl(proxyUri.AbsoluteUri, out normalized, out err) ? normalized : null;
        }
        catch
        {
            return null;
        }
    }

    public void ApplyProxyEnvironment(ProcessStartInfo psi, bool resolveSystemProxyForCli = false)
    {
        EnsureLoadedClean();
        ProxyMode mode = EffectiveProxyMode;
        if (mode == ProxyMode.None)
        {
            foreach (string key in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy" })
                psi.EnvironmentVariables.Remove(key);
            return;
        }
        if (mode == ProxyMode.System)
        {
            if (resolveSystemProxyForCli
                && !psi.EnvironmentVariables.ContainsKey("HTTPS_PROXY")
                && !psi.EnvironmentVariables.ContainsKey("https_proxy"))
            {
                string winProxy = TryResolveWindowsSystemProxy("https://chatgpt.com/");
                if (!String.IsNullOrEmpty(winProxy))
                {
                    psi.EnvironmentVariables["HTTP_PROXY"] = winProxy;
                    psi.EnvironmentVariables["HTTPS_PROXY"] = winProxy;
                    psi.EnvironmentVariables["ALL_PROXY"] = winProxy;
                    psi.EnvironmentVariables["NO_PROXY"] = "localhost,127.0.0.1,::1";
                }
            }
            return;
        }
        string proxy = GetValidatedCustomProxyOrThrow();
        psi.EnvironmentVariables["HTTP_PROXY"] = proxy;
        psi.EnvironmentVariables["HTTPS_PROXY"] = proxy;
        psi.EnvironmentVariables["ALL_PROXY"] = proxy;
        psi.EnvironmentVariables["NO_PROXY"] = "localhost,127.0.0.1,::1";
    }

    public string FormatProxyBadge()
    {
        if (HasLoadError)
            return I18n.T("Settings Error", "设置异常");
        ProxyMode mode = EffectiveProxyMode;
        if (mode == ProxyMode.System)
            return I18n.T("System/Env Proxy", "系统/环境代理");
        if (mode == ProxyMode.Custom)
        {
            string norm, err;
            if (ValidateProxyUrl(current.CustomProxyUrl, out norm, out err))
                return I18n.T("Proxy ", "代理 ") + norm;
            return I18n.T("Custom Proxy", "自定义代理");
        }
        return I18n.T("Direct", "直连");
    }

    public void Save(SwitcherSettings updated)
    {
        if (updated == null) throw new SwitchError("Settings object is null.");
        var clean = updated.Clone();
        clean.Language = I18n.ToConfigValue(I18n.ParseLanguage(clean.Language));
        ProxyMode mode = ParseProxyMode(clean.ProxyMode);
        clean.ProxyMode = ProxyModeToConfigValue(mode);
        clean.CustomProxyUrl = (clean.CustomProxyUrl ?? "").Trim();
        clean.ClientExecutablePath = (clean.ClientExecutablePath ?? "").Trim();
        clean.CliExecutablePath = (clean.CliExecutablePath ?? "").Trim();
        clean.CustomLauncherPath = (clean.CustomLauncherPath ?? "").Trim();
        clean.CustomLauncherArgs = (clean.CustomLauncherArgs ?? "").Trim();
        clean.PostLaunchCommand = (clean.PostLaunchCommand ?? "").Trim();
        clean.PostLaunchArgs = (clean.PostLaunchArgs ?? "").Trim();

        if (mode == ProxyMode.Custom)
        {
            string normalized, err;
            if (!ValidateProxyUrl(clean.CustomProxyUrl, out normalized, out err))
                throw new SwitchError(err);
            clean.CustomProxyUrl = normalized;
        }
        else
        {
            // Never retain stale or unvalidated proxy URLs on disk when Custom mode is off
            clean.CustomProxyUrl = "";
        }

        SecurityPrimitives.EnsureManagedDataDirectory(dataRoot);
        string json = new JavaScriptSerializer().Serialize(clean);
        SecurityPrimitives.WriteAtomicBytes(settingsPath, Encoding.UTF8.GetBytes(json), true);
        current = clean;
        loadError = null;
    }

    public void Reload()
    {
        string err;
        current = LoadInternal(out err);
        loadError = err;
    }

    private SwitcherSettings LoadInternal(out string error)
    {
        error = null;
        var fallback = SwitcherSettings.CreateDefault();
        try
        {
            SecurityPrimitives.RejectReparse(settingsPath);
            if (!File.Exists(settingsPath)) return fallback;

            if (!SecurityPrimitives.IsOwnedByCurrentUserOrSystem(settingsPath))
            {
                error = I18n.T(
                    "settings.json is not owned by the current Windows user; custom launch & network settings are paused. Open Settings and re-save to reset.",
                    "settings.json 不属于当前 Windows 用户，已暂停联网与自定义启动配置。请在「设置」中核对并重新保存。");
                return fallback;
            }

            string json = Encoding.UTF8.GetString(SecurityPrimitives.ReadBounded(settingsPath, MaxSettingsBytes));
            var loaded = new JavaScriptSerializer().Deserialize<SwitcherSettings>(json);
            if (loaded == null)
            {
                error = I18n.T(
                    "settings.json is corrupted; network and launch operations are paused until fixed in Settings.",
                    "settings.json 格式损坏，已暂停联网与启动操作，请在「设置」中重新保存修复。");
                return fallback;
            }

            loaded.Language = I18n.ToConfigValue(I18n.ParseLanguage(loaded.Language));
            ProxyMode mode = ParseProxyMode(loaded.ProxyMode);
            loaded.ProxyMode = ProxyModeToConfigValue(mode);
            loaded.CustomProxyUrl = (loaded.CustomProxyUrl ?? "").Trim();
            loaded.ClientExecutablePath = (loaded.ClientExecutablePath ?? "").Trim();
            loaded.CliExecutablePath = (loaded.CliExecutablePath ?? "").Trim();
            loaded.CustomLauncherPath = (loaded.CustomLauncherPath ?? "").Trim();
            loaded.CustomLauncherArgs = (loaded.CustomLauncherArgs ?? "").Trim();
            loaded.PostLaunchCommand = (loaded.PostLaunchCommand ?? "").Trim();
            loaded.PostLaunchArgs = (loaded.PostLaunchArgs ?? "").Trim();

            if (!String.IsNullOrEmpty(loaded.CustomProxyUrl))
            {
                string norm, proxyErr;
                if (!ValidateProxyUrl(loaded.CustomProxyUrl, out norm, out proxyErr))
                {
                    loaded.CustomProxyUrl = "";
                    error = I18n.T(
                        "Stored custom proxy URL in settings.json is invalid or contains credentials. Open Settings to fix and re-save.",
                        "settings.json 中的代理配置无效或包含凭据信息，请在「设置」中修正并重新保存。");
                    return loaded;
                }
                loaded.CustomProxyUrl = mode == ProxyMode.Custom ? norm : "";
            }
            else if (mode == ProxyMode.Custom)
            {
                error = I18n.T(
                    "Proxy mode is set to Custom but CustomProxyUrl is empty. Open Settings to configure or switch to Direct.",
                    "代理模式为自定义但未填写地址，请在「设置」中补全或改为直连。");
            }

            return loaded;
        }
        catch (SwitchError ex)
        {
            error = ex.Message;
            return fallback;
        }
        catch (Exception)
        {
            error = I18n.T(
                "Unable to parse settings.json; network and launch operations are paused until fixed in Settings.",
                "无法解析 settings.json，已暂停联网与启动操作，请在「设置」中重新保存修复。");
            return fallback;
        }
    }
}
