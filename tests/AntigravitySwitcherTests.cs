using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class FakeCredentialSlot : ICredentialSlot
{
    private CredentialSnapshot current;
    public Action OnAfterClear;

    public CredentialSnapshot Read()
    {
        return current == null ? null : current.Clone();
    }

    public void Write(CredentialSnapshot snapshot)
    {
        WindowsCredentialSlot.ValidateSnapshot(snapshot);
        if (current != null) current.Dispose();
        current = snapshot.Clone();
    }

    public void ClearAntigravityOnly()
    {
        if (current != null)
        {
            current.Dispose();
            current = null;
        }
        if (OnAfterClear != null) OnAfterClear();
    }

    public void SeedRaw(byte[] blob)
    {
        Write(new CredentialSnapshot
        {
            Flags = 0,
            Type = WindowsCredentialSlot.GenericType,
            Persist = 2,
            Target = WindowsCredentialSlot.TargetName,
            UserName = "user",
            Comment = "",
            TargetAlias = null,
            Blob = (byte[])blob.Clone()
        });
    }
}

internal sealed class FakeGoogleVerifier : IGoogleIdentityVerifier
{
    public Dictionary<string, string> AccessTokenToEmail = new Dictionary<string, string>(StringComparer.Ordinal);
    public Action OnBeforeReturn;
    public int CallCount;

    public string VerifyEmail(string accessToken, CancellationToken token)
    {
        CallCount++;
        if (OnBeforeReturn != null) OnBeforeReturn();
        string email;
        if (!AccessTokenToEmail.TryGetValue(accessToken ?? "", out email))
            throw new SwitchError("Simulated Google UserInfo verification failed.");
        return email;
    }
}

internal static class AntigravitySwitcherTests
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

    private static string FakeJwt(string email)
    {
        string payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(Serializer.Serialize(new { email = email })))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return "hdr." + payload + ".sig";
    }

    private static byte[] BlobDirectEmail(string email, string rev)
    {
        return Encoding.UTF8.GetBytes(Serializer.Serialize(new
        {
            id_token_email = email,
            token = new { access_token = "at-" + rev, refresh_token = "rt-" + rev }
        }));
    }

    private static byte[] BlobJwt(string email, string rev)
    {
        return Encoding.UTF8.GetBytes(Serializer.Serialize(new
        {
            id_token = FakeJwt(email),
            token = new { access_token = "at-" + rev, refresh_token = "rt-" + rev }
        }));
    }

    private static byte[] BlobLabelLess(string accessToken, string refreshToken)
    {
        return Encoding.UTF8.GetBytes(Serializer.Serialize(new
        {
            token = new { access_token = accessToken, refresh_token = refreshToken }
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

    private static void VerifyWindowAndOptionalPng(AccountCatalog catalog, DpapiVaultStore vault, AntigravityRuntime runtime,
        FakeCredentialSlot slot, SettingsStore settings, string lang, string expectedSwitchLabel, int expectedCount, string optionalOutputPath)
    {
        I18n.SetLanguage(lang);
        var window = new MainWindow(catalog, vault, runtime, slot, settings, true);
        window.ReloadSnapshotSync();
        window.ShowInTaskbar = false;
        window.Left = -20000;
        window.Top = -20000;
        window.Show();
        window.UpdateLayout();

        var switchBtns = FindVisualChildren<Button>(window)
            .Where(b => Convert.ToString(b.Content) == expectedSwitchLabel)
            .ToList();
        Check(switchBtns.Count == expectedCount && switchBtns.All(b => b.IsEnabled),
            "Expected " + expectedCount + " enabled '" + expectedSwitchLabel + "' buttons, got " + switchBtns.Count);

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
        string sandbox = Path.Combine(Path.GetTempPath(), "ai-switcher-agy-test-" + Guid.NewGuid().ToString("N"));
        string dataRoot = Path.Combine(sandbox, "data");
        string fakeProfile = Path.Combine(sandbox, "profile");
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(fakeProfile);

        try
        {
            var settings = new SettingsStore(dataRoot);
            var catalog = new AccountCatalog(dataRoot);
            var slot = new FakeCredentialSlot();
            var verifier = new FakeGoogleVerifier();
            var vault = new DpapiVaultStore(dataRoot, fakeProfile, catalog, slot, verifier);

            // 0. Zero-preset check + JSON error redaction check
            string initErr;
            Check(catalog.LoadAll(out initErr).Count == 0 && initErr == null,
                "Fresh catalog must start empty with zero hardcoded accounts.");

            string secretMarker = "SYNTHETIC_SECRET_TOKEN_888";
            try
            {
                DpapiVaultStore.ParseJsonStrict(Encoding.UTF8.GetBytes("{\"token\":\"" + secretMarker));
                throw new Exception("Malformed credential JSON should have thrown SwitchError.");
            }
            catch (SwitchError ex)
            {
                Check(!ex.Message.Contains(secretMarker), "ParseJsonStrict leaked raw credential text in error message.");
            }

            // 1. Validate credential bounds (2560 ok, 2561 rejected, wrong target rejected)
            byte[] exact2560 = new byte[2560];
            for (int i = 0; i < exact2560.Length; i++) exact2560[i] = (byte)'a';
            WindowsCredentialSlot.ValidateSnapshot(new CredentialSnapshot
            {
                Target = WindowsCredentialSlot.TargetName, Type = 1, Persist = 2, Blob = exact2560
            });
            Blocked(() => WindowsCredentialSlot.ValidateSnapshot(new CredentialSnapshot
            {
                Target = WindowsCredentialSlot.TargetName, Type = 1, Persist = 2, Blob = new byte[2561]
            }), "2561-byte blob should be rejected.");
            Blocked(() => WindowsCredentialSlot.ValidateSnapshot(new CredentialSnapshot
            {
                Target = "other:target", Type = 1, Persist = 2, Blob = new byte[10]
            }), "Unrelated credential target should be rejected.");

            // 2. Auto-slot creation: v1 direct email, v1 JWT, and fingerprint-bound v2 GoogleUserInfo
            byte[] s1Direct = BlobDirectEmail("alex.dev@example.test", "s1-direct");
            slot.SeedRaw(s1Direct);
            bool created1;
            var saved1 = vault.CaptureCurrent(CancellationToken.None, out created1);
            Check(created1 && saved1.Key == "Slot1" && saved1.Email == "alex.dev@example.test",
                "Auto-create Slot1 from direct email failed.");

            byte[] s2Jwt = BlobJwt("sam.design@example.test", "s2-jwt");
            slot.SeedRaw(s2Jwt);
            bool created2;
            var saved2 = vault.CaptureCurrent(CancellationToken.None, out created2);
            Check(created2 && saved2.Key == "Slot2" && saved2.Email == "sam.design@example.test",
                "Auto-create Slot2 from JWT failed.");

            // P0-2: Label-less credential MUST NOT call verifier without explicit matching fingerprint consent!
            verifier.AccessTokenToEmail["at-s3-live"] = "morgan.ops@example.test";
            byte[] s3LabelLess = BlobLabelLess("at-s3-live", "rt-s3-fixed");
            slot.SeedRaw(s3LabelLess);
            verifier.CallCount = 0;
            Blocked(() => vault.CaptureCurrent(CancellationToken.None, null), "CaptureCurrent ran online verify without consent.");
            Blocked(() => vault.CaptureCurrent(CancellationToken.None, "wrong-sha256-fingerprint"), "CaptureCurrent ran online verify with mismatched fingerprint.");
            Blocked(() => vault.SwitchTo("Slot1", () => { }, CancellationToken.None), "SwitchTo attempted unsolicited online verify!");
            Blocked(() => vault.PrepareEnrollment(() => { }, () => { }, CancellationToken.None), "PrepareEnrollment attempted unsolicited online verify!");
            Check(verifier.CallCount == 0, "Google verifier was invoked without valid fingerprint-bound consent! CallCount=" + verifier.CallCount);

            // Now approve the exact fingerprint -> succeeds with 1 call
            string pendingSha;
            Check(vault.TryGetPendingOnlineVerifyFingerprint(catalog.LoadStrictForWrite(), out pendingSha),
                "TryGetPendingOnlineVerifyFingerprint returned false for unknown label-less blob.");
            bool created3;
            var saved3 = vault.CaptureCurrent(CancellationToken.None, out created3, pendingSha);
            Check(created3 && saved3.Key == "Slot3" && saved3.Email == "morgan.ops@example.test" && verifier.CallCount == 1,
                "Fingerprint-approved GoogleUserInfo capture failed.");

            // Re-capturing existing email updates Slot1 without creating duplicate
            slot.SeedRaw(s1Direct);
            bool createdAgain;
            var resaved1 = vault.CaptureCurrent(CancellationToken.None, out createdAgain);
            Check(!createdAgain && resaved1.Key == "Slot1", "Re-capturing existing email created a duplicate slot.");

            // 3. Offline refresh_token binding + rotated refresh_token refusal + mid-flight mutation check
            var accounts = catalog.LoadStrictForWrite();
            byte[] s3NewAccess = BlobLabelLess("at-s3-rotated-access", "rt-s3-fixed");
            slot.SeedRaw(s3NewAccess);
            string offlineEmail, diag;
            using (var snap = slot.Read())
            {
                Check(vault.TryResolveEmailOffline(snap, accounts, out offlineEmail, out diag)
                    && offlineEmail == "morgan.ops@example.test", "v2 offline refresh_token binding failed.");
            }

            byte[] s3RotatedRt = BlobLabelLess("at-s3-live", "rt-s3-brand-new");
            slot.SeedRaw(s3RotatedRt);
            using (var snap = slot.Read())
            {
                Check(!vault.TryResolveEmailOffline(snap, accounts, out offlineEmail, out diag),
                    "Rotated refresh_token must not resolve offline.");
            }

            // Mid-flight active slot mutation during online verify MUST abort save
            string rotatedSha;
            Check(vault.TryGetPendingOnlineVerifyFingerprint(accounts, out rotatedSha), "Expected pending fingerprint for rotated RT.");
            verifier.OnBeforeReturn = () => slot.SeedRaw(s1Direct);
            slot.SeedRaw(s3RotatedRt);
            Blocked(() => vault.CaptureCurrent(CancellationToken.None, rotatedSha), "Mid-flight slot mutation during online verify was not rejected.");
            verifier.OnBeforeReturn = null;

            // Conflicting direct + JWT email MUST be rejected
            byte[] conflictBlob = Encoding.UTF8.GetBytes(Serializer.Serialize(new
            {
                id_token_email = "alex.dev@example.test",
                id_token = FakeJwt("sam.design@example.test"),
                token = new { access_token = "a", refresh_token = "r" }
            }));
            slot.SeedRaw(conflictBlob);
            Blocked(() => vault.CaptureCurrent(CancellationToken.None), "Conflicting embedded labels were not rejected.");

            // 4. Switch transaction, non-blocking switch, tx-scoped auto-rollback, and P0-3 TOCTOU guards
            slot.SeedRaw(s1Direct);
            AntigravitySwitchReceipt rec1 = vault.SwitchTo("Slot2", () => { }, CancellationToken.None);
            Check(SecurityPrimitives.BytesEqual(rec1.WrittenBlob, s2Jwt) && vault.HasLastSwitch, "Switch Slot1->Slot2 failed.");

            using (var rec2 = vault.SwitchTo("Slot3", () => { }, CancellationToken.None))
            {
                Check(SecurityPrimitives.BytesEqual(rec2.WrittenBlob, s3LabelLess) && vault.HasLastSwitch, "Consecutive switch Slot2->Slot3 failed.");
                Check(vault.DescribeLastSwitch(slot.Read().ComputeBlobSha256Hex()).SourceKey == "Slot2", "LastSwitch source mismatch.");
                // Stale rec1 MUST NOT roll back rec2!
                Check(!vault.TryRollbackAfterLaunchFailure(rec1, () => { }), "Stale switch receipt rolled back a newer switch!");
                // Matching rec2 rolls back cleanly
                Check(vault.TryRollbackAfterLaunchFailure(rec2, () => { }), "Auto-rollback on launch failure returned false.");
                Check(!vault.HasLastSwitch && SecurityPrimitives.BytesEqual(slot.Read().Blob, s2Jwt), "Auto-rollback did not restore Slot2.");
            }
            rec1.Dispose();

            // P0-3 Race 1: Concurrent slot change before SwitchTo write MUST abort without clobbering!
            byte[] concurrentB = BlobDirectEmail("concurrent.b@example.test", "conc-b");
            slot.SeedRaw(s1Direct);
            int idleCalls = 0;
            Blocked(() => vault.SwitchTo("Slot2", () => { idleCalls++; if (idleCalls == 2) slot.SeedRaw(concurrentB); }, CancellationToken.None),
                "SwitchTo overwrote concurrent credential B!");
            Check(SecurityPrimitives.BytesEqual(slot.Read().Blob, concurrentB), "SwitchTo clobbered concurrent credential B.");

            // Unsaved brand-new outgoing email with embedded identity is auto-backed up into Slot4 before switching away
            byte[] brandNewOutgoing = BlobDirectEmail("casey.qa@example.test", "s4-auto");
            slot.SeedRaw(brandNewOutgoing);
            using (vault.SwitchTo("Slot1", () => { }, CancellationToken.None)) { }
            accounts = catalog.LoadStrictForWrite();
            Check(catalog.FindByEmail(accounts, "casey.qa@example.test") != null
                && File.Exists(vault.GetVaultPath("Slot4")), "Unsaved outgoing account was not auto-backed up during switch.");

            // P0-3 Race 2: Externally CLEARED slot (null) blocks RestoreLastSwitch!
            slot.ClearAntigravityOnly();
            Blocked(() => vault.RestoreLastSwitch(() => { }), "RestoreLastSwitch overwrote an externally cleared (empty) slot!");

            // External credential change also blocks RestoreLastSwitch
            slot.SeedRaw(BlobDirectEmail("alex.dev@example.test", "externally-rotated"));
            Blocked(() => vault.RestoreLastSwitch(() => { }), "RestoreLastSwitch overwrote an externally modified slot.");
            vault.DismissLastSwitch();
            Check(!vault.HasLastSwitch, "DismissLastSwitch failed.");

            // 5. Fallback standalone OAuth token guard blocks switch
            string geminiDir = Path.Combine(fakeProfile, ".gemini");
            Directory.CreateDirectory(geminiDir);
            string fallbackFile = Path.Combine(geminiDir, "jetski-standalone-oauth-token");
            File.WriteAllText(fallbackFile, "test");
            Blocked(() => vault.SwitchTo("Slot2", () => { }, CancellationToken.None), "Fallback token file did not block switch.");
            File.Delete(fallbackFile);

            // 6. Enrollment saves outgoing, clears slot, auto-restores if empty, and NEVER clobbers concurrent B!
            slot.SeedRaw(s1Direct);
            bool launchCalled = false;
            Blocked(() => vault.PrepareEnrollment(() => { }, () => { launchCalled = true; throw new SwitchError("simulated launch fail"); }, CancellationToken.None),
                "Expected launch failure to propagate.");
            Check(launchCalled && SecurityPrimitives.BytesEqual(slot.Read().Blob, s1Direct),
                "Enrollment did not restore previous credential when slot remained empty.");

            // P0-3 Race 3: Concurrent B written before PrepareEnrollment clears -> MUST NOT delete B!
            slot.SeedRaw(s1Direct);
            int enrollIdle = 0;
            Blocked(() => vault.PrepareEnrollment(() => { enrollIdle++; if (enrollIdle == 2) slot.SeedRaw(concurrentB); }, () => { }, CancellationToken.None),
                "PrepareEnrollment cleared concurrent credential B!");
            Check(SecurityPrimitives.BytesEqual(slot.Read().Blob, concurrentB), "PrepareEnrollment deleted concurrent credential B.");

            // P0-3 Race 4: Concurrent B written right after clear -> catch compensation MUST NOT overwrite B with A!
            slot.SeedRaw(s1Direct);
            slot.OnAfterClear = () => { slot.OnAfterClear = null; slot.SeedRaw(concurrentB); };
            Blocked(() => vault.PrepareEnrollment(() => { }, () => { }, CancellationToken.None),
                "PrepareEnrollment should fail readback when concurrent B appeared.");
            Check(SecurityPrimitives.BytesEqual(slot.Read().Blob, concurrentB),
                "PrepareEnrollment catch compensation overwrote concurrent credential B with A!");

            // 7. Manual slot add, duplicate reject, hide/restore, delete, and P1-9 fail-closed DeleteSlotAndBackup
            var slot5 = catalog.AddSlot("taylor.ml@example.test", "Research");
            Check(slot5.Key == "Slot5", "Manual slot numbering failed.");
            Blocked(() => catalog.AddSlot("taylor.ml@example.test", ""), "Duplicate email allowed.");
            var tempSlot = catalog.AddSlot("temp.remove@example.test", "Temp");
            vault.DeleteSlotAndBackup(tempSlot.Key, tempSlot.Email);
            Check(catalog.FindByKey(catalog.LoadStrictForWrite(), tempSlot.Key) == null, "DeleteSlotAndBackup failed.");

            catalog.SetHidden("Slot5", true);
            string err;
            Check(catalog.LoadAll(out err).First(a => a.Key == "Slot5").Hidden && err == null, "Hide slot failed.");
            catalog.SetHidden("Slot5", false);

            // Fail-closed corruption test for BOTH AddSlot and DeleteSlotAndBackup (preserves .dpapi!)
            string corruptDir = Path.Combine(sandbox, "corrupt-test");
            string corruptVaultDir = Path.Combine(corruptDir, "vault");
            Directory.CreateDirectory(corruptVaultDir);
            string preciousBackup = Path.Combine(corruptVaultDir, "Slot1.dpapi");
            File.WriteAllText(preciousBackup, "dpapi-stub");
            File.WriteAllText(Path.Combine(corruptDir, "accounts.json"), "{ invalid json");
            var corruptCat = new AccountCatalog(corruptDir);
            var corruptVault = new DpapiVaultStore(corruptDir, fakeProfile, corruptCat, slot, verifier);
            string corruptErr;
            corruptCat.LoadAll(out corruptErr);
            Check(!String.IsNullOrEmpty(corruptErr), "Corrupt catalog did not report error.");
            Blocked(() => corruptCat.AddSlot("ok@example.test", ""), "Corrupt catalog allowed AddSlot.");
            Blocked(() => corruptVault.DeleteSlotAndBackup("Slot1", "alex.dev@example.test"), "Corrupt catalog allowed DeleteSlotAndBackup.");
            Check(File.Exists(preciousBackup), "DeleteSlotAndBackup deleted backup file despite corrupt catalog!");

            // 8. DetachedLauncher (with PROC_THREAD_ATTRIBUTE_HANDLE_LIST) spawns clean child
            int childPid = DetachedLauncher.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
                Arguments = "/c echo detached-ok",
                WorkingDirectory = sandbox
            });
            Check(childPid > 0, "DetachedLauncher did not return valid PID.");

            // 9. Unconditional WPF 6-card non-deadlock check (+ optional 150% DPI EN & ZH PNG previews)
            slot.SeedRaw(BlobDirectEmail("taylor.ml@example.test", "s5-demo"));
            vault.CaptureCurrent(CancellationToken.None);
            catalog.AddSlot("jordan.sandbox@example.test", "Sandbox");

            catalog.UpdateMetadata("Slot1", "Main Dev", "Primary");
            catalog.UpdateMetadata("Slot2", "UI Studio", "Cooldown");
            catalog.UpdateMetadata("Slot3", "Cloud Ops", "Frequent");
            catalog.UpdateMetadata("Slot4", "QA Lab", null);
            catalog.UpdateMetadata("Slot5", "Research", "Backup");

            slot.SeedRaw(s1Direct);
            using (vault.SwitchTo("Slot5", () => { }, CancellationToken.None)) { }

            var fakeRuntime = new AntigravityRuntime(fakeProfile, settings);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            VerifyWindowAndOptionalPng(catalog, vault, fakeRuntime, slot, settings, "en", "Switch & Launch", 4,
                args.Length >= 1 ? args[0] : null);

            catalog.UpdateMetadata("Slot1", "主力开发", "主力");
            catalog.UpdateMetadata("Slot2", "设计工作台", "额度冷却中");
            catalog.UpdateMetadata("Slot3", "云端运维", "高频常用");
            catalog.UpdateMetadata("Slot4", "测试账号", null);
            catalog.UpdateMetadata("Slot5", "研究备用", "备用");
            catalog.UpdateMetadata("Slot6", "新号待录", null);
            VerifyWindowAndOptionalPng(catalog, vault, fakeRuntime, slot, settings, "zh", "切换并启动", 4,
                args.Length >= 2 ? args[1] : null);
            app.Shutdown();

            Console.WriteLine("PASS [Antigravity synthetic suite]: zero-preset auto-enrollment, fingerprint-bound online consent, TOCTOU slot guards, 2560B bounds, tx-scoped rollback, fail-closed delete/catalog, DetachedLauncher handle-list, i18n, and WPF 6-card UI checks"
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
            try { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, true); }
            catch { }
        }
    }
}
