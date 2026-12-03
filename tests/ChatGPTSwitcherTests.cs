using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class ChatGPTSwitcherTests
{
    private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("ASSERT FAILED: " + message);
    }

    private static void Blocked(Action action, string message)
    {
        try { action(); }
        catch (SwitchError) { return; }
        throw new Exception("EXPECTED SwitchError: " + message);
    }

    private static string Token(object value)
    {
        return "fixture." + Convert.ToBase64String(Encoding.UTF8.GetBytes(Serializer.Serialize(value)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".fixture";
    }

    private static byte[] Login(string name, string revision = "original", string plan = "plus", string workspace = null, long? expUnix = null)
    {
        var identity = new Dictionary<string, object>
        {
            { "email", name + "@example.test" },
            { "https://api.openai.com/auth", new { chatgpt_user_id = "test-user-" + name, chatgpt_plan_type = plan } }
        };
        if (expUnix.HasValue) identity["exp"] = expUnix.Value;
        string token = Token(identity);
        return Encoding.UTF8.GetBytes(Serializer.Serialize(new
        {
            auth_mode = "chatgpt",
            tokens = new
            {
                account_id = workspace ?? "test-account-" + name,
                access_token = token,
                id_token = token,
                refresh_token = "fictional-" + revision
            }
        }));
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        if (root == null) yield break;
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            var typed = child as T;
            if (typed != null) yield return typed;
            foreach (var sub in FindVisualChildren<T>(child))
                yield return sub;
        }
    }

    private static void VerifyWindowAndOptionalPng(AccountVault vault, SettingsStore settings,
        string lang, string expectedSwitchLabel, string optionalOutputPath)
    {
        I18n.SetLanguage(lang);
        var window = new MainWindow(vault, settings, true);
        window.ReloadSnapshotSync(false);
        window.ShowInTaskbar = false;
        window.Left = -20000;
        window.Top = -20000;
        window.Show();
        window.UpdateLayout();

        var switchButtons = FindVisualChildren<Button>(window)
            .Where(b => Convert.ToString(b.Content) == expectedSwitchLabel)
            .ToList();
        Check(switchButtons.Count == 2 && switchButtons.All(b => b.IsEnabled),
            "Expected 2 enabled '" + expectedSwitchLabel + "' buttons in pending-match state, got " + switchButtons.Count);

        if (!String.IsNullOrEmpty(optionalOutputPath))
        {
            double scale = 1.5;
            var contentEl = window.Content as FrameworkElement;
            double w = contentEl != null && contentEl.ActualWidth > 0 ? contentEl.ActualWidth : window.ActualWidth;
            double h = contentEl != null && contentEl.ActualHeight > 0 ? contentEl.ActualHeight : window.ActualHeight;
            var target = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            target.Render(contentEl ?? (Visual)window);

            string outDir = Path.GetDirectoryName(Path.GetFullPath(optionalOutputPath));
            if (!String.IsNullOrEmpty(outDir) && !Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var fs = File.Create(optionalOutputPath)) encoder.Save(fs);
        }

        window.Close();
    }

    [STAThread]
    public static int Main(string[] args)
    {
        I18n.SetLanguage(UiLanguage.English);
        string temp = Path.Combine(Path.GetTempPath(), "ai-switcher-chatgpt-test-" + Guid.NewGuid().ToString("N"));
        var fixture = new AccountVault(temp, Path.Combine(temp, "unused"));
        string sandbox = fixture.CreateWorkDirectory();
        try
        {
            string home = Path.Combine(sandbox, "test-home");
            string root = Path.Combine(sandbox, "test-vault");
            Directory.CreateDirectory(home);
            var settings = new SettingsStore(root);
            var vault = new AccountVault(root, home);
            var codex = new CodexLocal(vault, settings);

            // 1. SettingsStore strict proxy validation (no UserInfo, HTTP/HTTPS only, no input echo, fail-closed corrupt file)
            Check(settings.EffectiveProxyMode == ProxyMode.None && !settings.HasLoadError,
                "Default proxy mode should be Direct/None with no load error.");
            string norm, err;
            Check(SettingsStore.ValidateProxyUrl("http://127.0.0.1:7890", out norm, out err) && norm == "http://127.0.0.1:7890",
                "Valid HTTP proxy URL rejected.");
            Check(SettingsStore.ValidateProxyUrl("https://127.0.0.1:8443", out norm, out err) && norm == "https://127.0.0.1:8443",
                "Valid HTTPS proxy URL rejected.");
            Check(!SettingsStore.ValidateProxyUrl("http://demo:SyntheticPass99@127.0.0.1:7890", out norm, out err)
                && !err.Contains("SyntheticPass99"),
                "Proxy URL with UserInfo was accepted or echoed credentials in error message.");
            Check(!SettingsStore.ValidateProxyUrl("socks5://127.0.0.1:1080", out norm, out err),
                "SOCKS5 scheme should be rejected for cross-client transport parity.");
            Check(!SettingsStore.ValidateProxyUrl("http://127.0.0.1:7890/path?x=1", out norm, out err),
                "Proxy URL with path/query accepted.");
            Check(!SettingsStore.ValidateProxyUrl("http://127.0.0.1:7890; calc.exe", out norm, out err),
                "Proxy URL with shell metacharacters accepted.");

            // Fake codex.exe for isolated CLI StartInfo check (works cleanly on CI)
            string fakeCli = Path.Combine(sandbox, "fake-codex.exe");
            File.WriteAllText(fakeCli, "stub");
            var cfg = SwitcherSettings.CreateDefault();
            cfg.CliExecutablePath = fakeCli;
            cfg.ProxyMode = "none";
            settings.Save(cfg);

            var psiDirect = codex.BuildCliStartInfo(home, "login");
            Check(psiDirect.FileName == fakeCli && psiDirect.EnvironmentVariables["CODEX_HOME"] == home
                && !psiDirect.EnvironmentVariables.ContainsKey("HTTPS_PROXY")
                && !psiDirect.EnvironmentVariables.ContainsKey("OPENAI_API_KEY"),
                "Direct CLI StartInfo isolation failed.");

            cfg.ProxyMode = "custom";
            cfg.CustomProxyUrl = "http://127.0.0.1:7890";
            settings.Save(cfg);
            var psiProxy = codex.BuildCliStartInfo(home, "login");
            Check(psiProxy.EnvironmentVariables["HTTPS_PROXY"] == "http://127.0.0.1:7890"
                && psiProxy.EnvironmentVariables["NO_PROXY"] == "localhost,127.0.0.1,::1",
                "Custom proxy injection failed.");

            // Switching back to Direct MUST clear CustomProxyUrl on disk
            cfg.ProxyMode = "none";
            settings.Save(cfg);
            settings.Reload();
            Check(String.IsNullOrEmpty(settings.Current.CustomProxyUrl), "CustomProxyUrl lingered after switching off Custom mode.");

            // Corrupted settings.json must set LoadError (fail closed)
            string badSettingsDir = Path.Combine(sandbox, "bad-settings");
            Directory.CreateDirectory(badSettingsDir);
            File.WriteAllText(Path.Combine(badSettingsDir, "settings.json"), "{\"ProxyMode\":\"custom\",\"CustomProxyUrl\":\"http://u:p@127.0.0.1:7890\"}");
            var badSettings = new SettingsStore(badSettingsDir);
            Check(badSettings.HasLoadError, "Credentialed proxy in settings.json did not trigger HasLoadError.");

            // Unrelated non-empty data dir must refuse ACL modification
            string unrelatedDir = Path.Combine(sandbox, "unrelated-existing");
            Directory.CreateDirectory(unrelatedDir);
            File.WriteAllText(Path.Combine(unrelatedDir, "notes.txt"), "user data");
            Blocked(() => SecurityPrimitives.EnsureManagedDataDirectory(unrelatedDir),
                "EnsureManagedDataDirectory accepted an unrelated non-empty folder.");

            // Malformed JSON error redaction check (never echo secret fragments)
            string secretMarker = "SYNTHETIC_SECRET_TOKEN_999";
            try
            {
                Account.Json("{\"broken\":\"" + secretMarker);
                throw new Exception("Malformed JSON should have thrown SwitchError.");
            }
            catch (SwitchError ex)
            {
                Check(!ex.Message.Contains(secretMarker), "Account.Json leaked raw JSON fragment in exception message.");
            }

            // 2. Account identity, token expiry, multi-workspace isolation & DPAPI roundtrip
            long futureExp = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds();
            long pastExp = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeSeconds();

            byte[] first = Login("alex", plan: "business", workspace: "ws-team-alpha", expUnix: futureExp);
            byte[] other = Login("sam", plan: "plus", workspace: "ws-personal-sam", expUnix: futureExp);
            byte[] third = Login("sam", plan: "business", workspace: "ws-team-beta", expUnix: pastExp);
            byte[] refreshed = Login("alex", revision: "refreshed-2", plan: "business", workspace: "ws-team-alpha", expUnix: futureExp);

            Check(Account.Parse(first).Key == Account.Parse(refreshed).Key, "Identity changed when tokens refreshed.");
            Check(!Account.Parse(first).IsAccessTokenExpired && Account.Parse(third).IsAccessTokenExpired, "Token expiry detection failed.");
            Blocked(() => Account.Parse(Encoding.UTF8.GetBytes("{}")), "Invalid auth accepted.");

            File.WriteAllBytes(vault.ActivePath, first);
            var savedFirst = vault.Save(first);
            var savedOther = vault.Save(other);
            var savedTeam = vault.Save(third);

            Check(savedOther.Email == savedTeam.Email && savedOther.Key != savedTeam.Key, "Same-email workspaces were merged.");
            Check(savedOther.BadgeLabel.Contains("Plus") && savedTeam.BadgeLabel.Contains("Business")
                && savedFirst.ToString() != savedTeam.ToString(), "Workspace labels failed to distinguish workspaces.");
            Check(SecurityPrimitives.BytesEqual(vault.Load(savedFirst.Key), first), "DPAPI round trip failed.");
            Check(!SecurityPrimitives.BytesEqual(File.ReadAllBytes(Path.Combine(root, savedFirst.Key + ".dpapi")), first), "Vault stored raw auth.");

            int unreadable;
            Check(vault.List(out unreadable).Count == 3 && unreadable == 0, "Account list incorrect.");

            // 3. Auto-sync refreshed active token for saved accounts only
            Check(vault.SyncActiveIfSaved(refreshed), "Auto-sync did not update refreshed active account.");
            Check(SecurityPrimitives.BytesEqual(vault.Load(savedFirst.Key), refreshed), "Auto-sync did not persist refreshed bytes.");
            Check(!vault.SyncActiveIfSaved(refreshed), "Auto-sync rewrote identical bytes.");
            byte[] unsavedAccount = Login("unsaved", plan: "free");
            Check(!vault.SyncActiveIfSaved(unsavedAccount), "Auto-sync should not enroll unsaved accounts.");

            File.WriteAllBytes(vault.ActivePath, first);
            vault.Save(first);

            // 4. Process guard + non-blocking consecutive switches + archive + transaction-scoped auto-rollback + restore
            Blocked(() => vault.Switch(savedOther.Key, () => { throw new SwitchError("fixture running"); }), "Switch ignored process guard.");
            Check(!vault.HasRecovery && SecurityPrimitives.BytesEqual(AccountVault.ReadAuth(vault.ActivePath), first), "Blocked switch changed login.");

            ChatGptSwitchReceipt receipt1 = vault.Switch(savedOther.Key, () => { }, savedFirst.Key);
            Check(SecurityPrimitives.BytesEqual(receipt1.WrittenBytes, other) && vault.HasRecovery
                && SecurityPrimitives.BytesEqual(AccountVault.ReadAuth(vault.ActivePath), other), "First switch failed.");

            using (var receipt2 = vault.Switch(savedTeam.Key, () => { }, savedOther.Key))
            {
                Check(SecurityPrimitives.BytesEqual(receipt2.WrittenBytes, third) && vault.HasRecovery
                    && SecurityPrimitives.BytesEqual(AccountVault.ReadAuth(vault.ActivePath), third),
                    "Consecutive switch without prior confirmation failed.");
                Check(Directory.GetFiles(root, "recovery-archived-*.dpapi").Length == 1,
                    "Previous recovery backup was not archived during consecutive switch.");
                Check(vault.DescribePending(savedTeam.Key).SourceKey == savedOther.Key,
                    "Recovery source did not reflect latest outgoing account.");
                // Stale receipt1 MUST NOT roll back receipt2!
                Check(!vault.RollbackIfLaunchFailed(receipt1, () => { }), "Stale switch receipt rolled back a newer switch!");
            }
            receipt1.Dispose();

            using (var receipt3 = vault.Switch(savedFirst.Key, () => { }, savedTeam.Key))
            {
                Check(vault.RollbackIfLaunchFailed(receipt3, () => { }), "RollbackIfLaunchFailed returned false for matching receipt.");
                Check(!vault.HasRecovery && SecurityPrimitives.BytesEqual(AccountVault.ReadAuth(vault.ActivePath), third),
                    "RollbackIfLaunchFailed did not restore previous auth.");
            }

            using (vault.Switch(savedOther.Key, () => { }, savedTeam.Key)) { }
            vault.Restore(() => { });
            Check(!vault.HasRecovery && SecurityPrimitives.BytesEqual(AccountVault.ReadAuth(vault.ActivePath), third), "Manual Restore failed.");

            using (vault.Switch(savedFirst.Key, () => { }, savedTeam.Key)) { }
            vault.DismissRecovery();
            Check(!vault.HasRecovery && SecurityPrimitives.BytesEqual(AccountVault.ReadAuth(vault.ActivePath), first), "DismissRecovery failed.");

            // 5. Metadata alias & safe delete
            vault.SetAlias(savedFirst.Key, "Primary Team");
            vault.SetAlias(savedOther.Key, "Personal Plus");
            var meta = vault.LoadAllMetadata();
            Check(meta[savedFirst.Key].Alias == "Primary Team" && meta[savedOther.Key].Alias == "Personal Plus", "Alias persistence failed.");

            byte[] tempToDelete = Login("tempdel", plan: "free");
            var savedDel = vault.Save(tempToDelete);
            vault.Delete(savedDel.Key);
            Check(!vault.HasSaved(savedDel.Key) && File.Exists(vault.ActivePath), "Delete failed or touched active login.");

            // 6. Temporary directory cleanup guard + startup orphan cleanup
            string temporary = vault.CreateWorkDirectory();
            File.WriteAllBytes(Path.Combine(temporary, "auth.json"), other);
            Blocked(() => vault.RemoveWorkDirectory(root), "Accepted deletion of vault root.");
            vault.CleanupOrphanedWorkDirectories();
            Check(!Directory.Exists(temporary) && Directory.Exists(root), "Orphan temporary cleanup failed.");

            // 7. Quota parsing, bilingual labels & strict workspace isolation
            long reset5h = DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeSeconds();
            long resetWeek = DateTimeOffset.UtcNow.AddDays(4).ToUnixTimeSeconds();
            string source = "{\"rateLimits\":{\"primary\":{\"windowDurationMins\":300,\"usedPercent\":22,\"resetsAt\":" + reset5h
                + "},\"secondary\":{\"windowDurationMins\":10080,\"usedPercent\":9.5,\"resetsAt\":" + resetWeek + "}}}";
            var ownQuota = Account.Json(source);
            ownQuota["accountId"] = savedOther.AccountId;
            var parsedSnap = QuotaRpc.ParseVerifiedSnapshot(savedOther, ownQuota);
            Check(parsedSnap.Primary != null && Math.Abs(parsedSnap.Primary.RemainingPercent - 78) < 0.01
                && parsedSnap.Secondary != null && Math.Abs(parsedSnap.Secondary.RemainingPercent - 90.5) < 0.01,
                "Structured quota parsing incorrect.");
            Check(parsedSnap.Primary.DisplayLabel == "5h Quota" && parsedSnap.Secondary.DisplayLabel == "Weekly Quota",
                "English quota window labels incorrect.");
            I18n.SetLanguage(UiLanguage.Chinese);
            Check(parsedSnap.Primary.DisplayLabel == "5 小时额度" && parsedSnap.Secondary.DisplayLabel == "周额度",
                "Chinese quota window labels incorrect.");
            I18n.SetLanguage(UiLanguage.English);

            Blocked(() => QuotaRpc.ParseVerifiedSnapshot(savedTeam, ownQuota), "Displayed personal quota under same-email team.");
            ownQuota["accountId"] = null;
            Blocked(() => QuotaRpc.ParseVerifiedSnapshot(savedTeam, ownQuota), "Displayed quota with null workspace.");
            ownQuota.Remove("accountId");
            Blocked(() => QuotaRpc.ParseVerifiedSnapshot(savedFirst, ownQuota), "Displayed quota without workspace.");

            var identity = new Dictionary<string, object>
            {
                { "account", new Dictionary<string, object> { { "email", savedTeam.Email } } },
                { "workspaceRouting", new Dictionary<string, object> { { "chatgptAccountId", savedTeam.AccountId } } }
            };
            QuotaRpc.CheckIdentity(savedTeam, identity);
            Blocked(() => QuotaRpc.CheckIdentity(savedOther, identity), "Accepted conflicting workspace routing for same email.");

            // 8. Unconditional WPF UI non-deadlock verification (+ optional PNG preview export)
            vault.SaveQuotaCache(savedFirst.Key, new QuotaSnapshot
            {
                FetchedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Primary = new QuotaWindowInfo { RemainingPercent = 78, WindowMinutes = 300, ResetsAtUnix = reset5h },
                Secondary = new QuotaWindowInfo { RemainingPercent = 90.5, WindowMinutes = 10080, ResetsAtUnix = resetWeek }
            });
            vault.SaveQuotaCache(savedOther.Key, new QuotaSnapshot
            {
                FetchedAtUnix = DateTimeOffset.UtcNow.AddMinutes(-12).ToUnixTimeSeconds(),
                Primary = new QuotaWindowInfo { RemainingPercent = 24, WindowMinutes = 300, ResetsAtUnix = reset5h },
                Secondary = new QuotaWindowInfo { RemainingPercent = 64, WindowMinutes = 10080, ResetsAtUnix = resetWeek }
            });
            using (vault.Switch(savedOther.Key, () => { })) { }
            using (vault.Switch(savedFirst.Key, () => { })) { }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            VerifyWindowAndOptionalPng(vault, settings, "en", "Switch & Launch", args.Length >= 1 ? args[0] : null);
            vault.SetAlias(savedFirst.Key, "主力工作区");
            vault.SetAlias(savedOther.Key, "备用 Plus");
            VerifyWindowAndOptionalPng(vault, settings, "zh", "切换并启动", args.Length >= 2 ? args[1] : null);
            app.Shutdown();

            Console.WriteLine("PASS [ChatGPT synthetic suite]: proxy/settings validation, redaction, DPAPI, auto-sync, non-blocking switch, tx-scoped rollback, restore, workspace quota verification, i18n, and WPF non-deadlock UI checks"
                + (args.Length >= 1 ? " (+ 150% DPI PNG previews)." : " (PNG export skipped)."));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            try { fixture.RemoveWorkDirectory(sandbox); }
            catch { }
            try { if (Directory.Exists(temp)) SecurityPrimitives.DeleteDirectorySafely(temp); }
            catch { }
        }
    }
}
