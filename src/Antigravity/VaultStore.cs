using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal enum SlotVaultState
{
    NotSaved,
    Verified,
    CorruptOrUnreadable
}

internal sealed class AccountSlotStatus
{
    public AccountEntry Entry;
    public SlotVaultState VaultState;
    public DateTime? SavedUtc;
    public string VaultNote;
    public bool IsCurrent;
}

internal sealed class LastSwitchBackup
{
    public string TransactionId;
    public string SourceKey;
    public string SourceEmail;
    public string TargetKey;
    public string TargetEmail;
    public string WrittenBlobSha256;
    public string SwitchedUtc;
    public bool TargetMatchesCurrent;
    public bool SourceMatchesCurrent;
}

internal sealed class AntigravitySwitchReceipt : IDisposable
{
    public byte[] WrittenBlob;
    public string TransactionId;
    public bool CreatedBackup;

    public void Dispose()
    {
        SecurityPrimitives.ZeroBytes(WrittenBlob);
        WrittenBlob = null;
    }
}

internal interface IGoogleIdentityVerifier
{
    string VerifyEmail(string accessToken, CancellationToken token);
}

internal sealed class HttpGoogleIdentityVerifier : IGoogleIdentityVerifier
{
    private const string UserInfoUrl = "https://openidconnect.googleapis.com/v1/userinfo";
    private readonly SettingsStore settings;

    public HttpGoogleIdentityVerifier(SettingsStore settingsStore)
    {
        settings = settingsStore;
    }

    public string VerifyEmail(string accessToken, CancellationToken token)
    {
        settings.EnsureLoadedClean();
        if (String.IsNullOrWhiteSpace(accessToken))
        {
            throw new SwitchError(I18n.T(
                "Active credential is missing an access token. Sign in inside Antigravity and try again.",
                "凭据缺少访问令牌，请在 Antigravity 内重新登录后再保存。"));
        }

        ProxyMode mode = settings.EffectiveProxyMode;
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = mode != ProxyMode.None
        };
        if (mode == ProxyMode.System)
        {
            handler.Proxy = WebRequest.GetSystemWebProxy();
        }
        else if (mode == ProxyMode.Custom)
        {
            string proxy = settings.GetValidatedCustomProxyOrThrow();
            handler.Proxy = new WebProxy(proxy);
        }

        using (handler)
        using (var client = new HttpClient(handler))
        using (var request = new HttpRequestMessage(HttpMethod.Get, UserInfoUrl))
        {
            client.Timeout = TimeSpan.FromSeconds(12);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            HttpResponseMessage response = null;
            try
            {
                response = client.SendAsync(request, token).GetAwaiter().GetResult();
                if ((int)response.StatusCode == 401)
                {
                    throw new SwitchError(I18n.T(
                        "Google access token expired. Sign in inside Antigravity and click 'Save Active' again.",
                        "Google 登录令牌已过期，请在 Antigravity 内重新登录后再点「保存当前登录」。原记录未覆盖。"));
                }
                if (!response.IsSuccessStatusCode)
                {
                    throw new SwitchError(I18n.F(
                        "Google identity check returned HTTP {0}. Existing records were not modified.",
                        "Google 身份核实返回状态 {0}，原记录未覆盖。", (int)response.StatusCode));
                }

                string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                Dictionary<string, object> info;
                try
                {
                    info = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(body);
                }
                catch
                {
                    info = null;
                }
                if (info == null)
                {
                    throw new SwitchError(I18n.T(
                        "Could not parse identity payload returned by Google.",
                        "Google 返回的身份数据无法解析，原记录未覆盖。"));
                }

                object verifiedObj;
                if (!info.TryGetValue("email_verified", out verifiedObj) || !(verifiedObj is bool) || !(bool)verifiedObj)
                {
                    throw new SwitchError(I18n.T(
                        "Google account email is not marked as verified.",
                        "Google 账号邮箱未通过已验证校验，原记录未覆盖。"));
                }

                string sub = GetString(info, "sub");
                string email = AccountCatalog.NormalizeEmail(GetString(info, "email"));
                if (String.IsNullOrWhiteSpace(sub) || !AccountCatalog.IsValidEmail(email))
                {
                    throw new SwitchError(I18n.T(
                        "Google returned an incomplete identity payload.",
                        "Google 返回的身份信息不完整，原记录未覆盖。"));
                }

                return email;
            }
            catch (SwitchError) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                throw new SwitchError(I18n.T(
                    "Unable to reach Google UserInfo to verify the account email. Check your network or proxy settings and retry.",
                    "暂时无法连接 Google 核实账号邮箱，请检查网络连接或「设置」中的代理配置后重试。原记录未覆盖。"));
            }
            finally
            {
                if (response != null) response.Dispose();
            }
        }
    }

    private static string GetString(Dictionary<string, object> map, string key)
    {
        object val;
        return map != null && map.TryGetValue(key, out val) ? val as string : null;
    }
}

internal sealed class DpapiVaultStore
{
    private const int MaxVaultFileBytes = 64 * 1024;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AIAccountSwitcher.Antigravity.v1");

    private readonly string dataRoot;
    private readonly string vaultDir;
    private readonly string lastSwitchPath;
    private readonly string fallbackTokenPath;
    private readonly AccountCatalog catalog;
    private readonly ICredentialSlot slot;
    private readonly IGoogleIdentityVerifier verifier;

    public DpapiVaultStore(string rootDirectory, string profileRoot, AccountCatalog accountCatalog,
        ICredentialSlot credentialSlot, IGoogleIdentityVerifier googleVerifier)
    {
        dataRoot = Path.GetFullPath(rootDirectory);
        vaultDir = Path.Combine(dataRoot, "vault");
        lastSwitchPath = Path.Combine(dataRoot, "last-switch.dpapi");
        fallbackTokenPath = Path.Combine(Path.GetFullPath(profileRoot), ".gemini", "jetski-standalone-oauth-token");
        catalog = accountCatalog;
        slot = credentialSlot;
        verifier = googleVerifier;
    }

    public string DataRoot { get { return dataRoot; } }
    public string VaultDir { get { return vaultDir; } }
    public bool HasLastSwitch { get { return File.Exists(lastSwitchPath); } }
    public DateTime LastSwitchWriteUtc { get { return File.Exists(lastSwitchPath) ? File.GetLastWriteTimeUtc(lastSwitchPath) : DateTime.MinValue; } }

    public string GetVaultPath(string key)
    {
        if (!AccountCatalog.IsValidKey(key))
            throw new SwitchError(I18n.T("Invalid account slot key.", "账号槽位标识无效。"));
        return Path.Combine(vaultDir, key + ".dpapi");
    }

    public void AssertAuthCompatibility()
    {
        SecurityPrimitives.RejectReparse(fallbackTokenPath);
        if (File.Exists(fallbackTokenPath))
        {
            throw new SwitchError(I18n.T(
                "Standalone OAuth fallback file (.gemini\\jetski-standalone-oauth-token) detected. Switching paused to prevent mixed credentials.",
                "检测到备用认证文件 (.gemini\\jetski-standalone-oauth-token)。为避免认证来源串号，已暂停切换，文件未改动。"));
        }
    }

    public string ComputeVaultFingerprint()
    {
        var sb = new StringBuilder();
        try
        {
            if (Directory.Exists(vaultDir))
            {
                foreach (string file in Directory.EnumerateFiles(vaultDir, "*.dpapi").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    var fi = new FileInfo(file);
                    sb.Append(fi.Name).Append(':').Append(fi.Length).Append(':').Append(fi.LastWriteTimeUtc.Ticks).Append('|');
                }
            }
            sb.Append("rec:").Append(LastSwitchWriteUtc.Ticks).Append('|');
            sb.Append("cat:").Append(catalog.CatalogWriteUtc.Ticks);
        }
        catch { }
        return sb.ToString();
    }

    public string ComputeActiveSlotFingerprint()
    {
        using (var active = slot.Read())
        {
            if (active == null) return "empty";
            return active.ComputeBlobSha256Hex();
        }
    }

    /// <summary>
    /// Inspects the active slot offline and returns true plus its exact SHA-256 fingerprint
    /// if a one-time Google UserInfo lookup is needed to identify this credential.
    /// </summary>
    public bool TryGetPendingOnlineVerifyFingerprint(List<AccountEntry> accounts, out string blobSha256)
    {
        blobSha256 = null;
        try
        {
            using (var active = slot.Read())
            {
                if (active == null) return false;
                if (HasEmbeddedIdentity(active.Blob)) return false;
                string email, diag;
                if (TryResolveEmailOffline(active, accounts, out email, out diag)) return false;
                blobSha256 = active.ComputeBlobSha256Hex();
                return !String.IsNullOrEmpty(blobSha256);
            }
        }
        catch
        {
            return false;
        }
    }

    public bool TryResolveEmailOffline(CredentialSnapshot snapshot, List<AccountEntry> accounts, out string email, out string diagnostic)
    {
        email = null;
        diagnostic = null;
        if (snapshot == null) return false;

        try
        {
            email = ResolveEmail(snapshot, accounts, false, null, CancellationToken.None);
            return !String.IsNullOrEmpty(email);
        }
        catch (SwitchError ex)
        {
            diagnostic = ex.Message;
            return false;
        }
        catch (Exception)
        {
            diagnostic = I18n.T("Unable to identify active credential offline.", "无法离线识别当前凭据身份。");
            return false;
        }
    }

    public string ResolveEmail(CredentialSnapshot snapshot, List<AccountEntry> accounts,
        bool allowOnline, string approvedOnlineBlobSha256, CancellationToken token)
    {
        if (snapshot == null || snapshot.Blob == null || snapshot.Blob.Length == 0)
            throw new SwitchError(I18n.T("Credential blob is empty.", "凭据内容为空。"));

        var doc = ParseJsonStrict(snapshot.Blob);
        string directEmail = AccountCatalog.NormalizeEmail(GetString(doc, "id_token_email"));
        string jwtEmail = TryExtractJwtEmail(doc);

        if (!String.IsNullOrEmpty(directEmail) && !String.IsNullOrEmpty(jwtEmail)
            && !String.Equals(directEmail, jwtEmail, StringComparison.OrdinalIgnoreCase))
        {
            throw new SwitchError(I18n.T(
                "Conflicting embedded email labels detected in credential; operation aborted.",
                "凭据内嵌邮箱标签相互冲突，为防止误覆盖已停止操作。"));
        }

        string embedded = !String.IsNullOrEmpty(directEmail) ? directEmail : jwtEmail;
        if (!String.IsNullOrEmpty(embedded))
        {
            if (!AccountCatalog.IsValidEmail(embedded))
                throw new SwitchError(I18n.T("Embedded email label is invalid.", "凭据内嵌邮箱格式无效。"));
            return embedded;
        }

        // Label-less Antigravity 2.32.1+ credential: exact refresh_token match against saved v2 records
        string matched = MatchSavedV2IdentityByRefreshToken(doc, accounts);
        if (!String.IsNullOrEmpty(matched))
            return matched;

        if (!allowOnline)
        {
            throw new SwitchError(I18n.T(
                "Active credential cannot be identified offline (label-less or rotated refresh token). Click 'Save Active' first to verify via Google UserInfo.",
                "当前活动凭据无法离线识别（无邮箱标签或续期令牌已轮换），请先点击「保存当前登录」核实并绑定后再操作。"));
        }

        string currentSha = snapshot.ComputeBlobSha256Hex();
        if (String.IsNullOrEmpty(approvedOnlineBlobSha256)
            || !String.Equals(approvedOnlineBlobSha256, currentSha, StringComparison.OrdinalIgnoreCase))
        {
            throw new SwitchError(I18n.T(
                "Active credential changed before online verification began. Please click 'Save Active' again to confirm.",
                "联网核实发起前活动凭据已发生变化，请重新点击「保存当前登录」确认。"));
        }

        var tok = GetDict(doc, "token");
        string accessToken = GetString(tok, "access_token");
        string refreshToken = GetString(tok, "refresh_token");
        if (String.IsNullOrWhiteSpace(accessToken) || String.IsNullOrWhiteSpace(refreshToken))
        {
            throw new SwitchError(I18n.T(
                "Active credential is missing access or refresh tokens. Sign in inside Antigravity first.",
                "活动凭据缺少访问或续期令牌，请在 Antigravity 内重新登录后再保存。"));
        }

        return verifier.VerifyEmail(accessToken, token);
    }

    private string MatchSavedV2IdentityByRefreshToken(Dictionary<string, object> activeDoc, List<AccountEntry> accounts)
    {
        var tok = GetDict(activeDoc, "token");
        string activeRefresh = GetString(tok, "refresh_token");
        if (String.IsNullOrEmpty(activeRefresh)) return null;

        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in accounts)
        {
            string path = GetVaultPath(entry.Key);
            if (!File.Exists(path)) continue;
            byte[] plain = null;
            byte[] blob = null;
            try
            {
                plain = SecurityPrimitives.UnprotectFile(path, Entropy, MaxVaultFileBytes);
                var rec = ParseJsonStrict(plain);
                int ver = GetInt(rec, "Version", -1);
                string source = GetString(rec, "IdentitySource");
                string target = GetString(rec, "Target");
                int type = GetInt(rec, "Type", -1);
                string recEmail = AccountCatalog.NormalizeEmail(GetString(rec, "Email"));
                if (ver != 2 || !String.Equals(source, "GoogleUserInfo", StringComparison.Ordinal)
                    || !String.Equals(target, WindowsCredentialSlot.TargetName, StringComparison.Ordinal)
                    || type != WindowsCredentialSlot.GenericType
                    || !String.Equals(recEmail, entry.Email, StringComparison.OrdinalIgnoreCase))
                    continue;

                string b64 = GetString(rec, "Blob");
                if (String.IsNullOrEmpty(b64)) continue;
                blob = Convert.FromBase64String(b64);
                var inner = ParseJsonStrict(blob);
                string savedRefresh = GetString(GetDict(inner, "token"), "refresh_token");
                if (!String.IsNullOrEmpty(savedRefresh) && String.Equals(savedRefresh, activeRefresh, StringComparison.Ordinal))
                    matches.Add(recEmail);
            }
            catch { }
            finally
            {
                SecurityPrimitives.ZeroBytes(plain);
                SecurityPrimitives.ZeroBytes(blob);
            }
        }

        if (matches.Count > 1)
        {
            throw new SwitchError(I18n.T(
                "Conflicting refresh_token bindings found across multiple slots; operation aborted.",
                "检测到多个槽位存在冲突的续期令牌绑定，已停止操作以防误覆盖。"));
        }
        return matches.Count == 1 ? matches.First() : null;
    }

    public AccountEntry CaptureCurrent(CancellationToken token, string approvedOnlineBlobSha256 = null)
    {
        bool created;
        return CaptureCurrent(token, out created, approvedOnlineBlobSha256);
    }

    public AccountEntry CaptureCurrent(CancellationToken token, out bool slotCreated, string approvedOnlineBlobSha256 = null)
    {
        slotCreated = false;
        var accounts = catalog.LoadStrictForWrite();
        using (var firstRead = slot.Read())
        {
            if (firstRead == null)
            {
                throw new SwitchError(I18n.T(
                    "Active Windows credential slot (gemini:antigravity) is empty. Sign in inside Antigravity first.",
                    "当前 Windows 凭据槽为空，请先在 Antigravity 内登录一个 Google 账号。"));
            }

            bool hadEmbedded = HasEmbeddedIdentity(firstRead.Blob);
            bool allowOnline = !String.IsNullOrEmpty(approvedOnlineBlobSha256);
            string email = ResolveEmail(firstRead, accounts, allowOnline, approvedOnlineBlobSha256, token);

            // Re-read active slot after resolution to prevent mid-flight slot changes
            if (!hadEmbedded)
            {
                using (var reRead = slot.Read())
                {
                    if (reRead == null || !firstRead.BlobEquals(reRead))
                    {
                        throw new SwitchError(I18n.T(
                            "Active credential changed during identity verification; save aborted. Please retry.",
                            "身份核实期间活动凭据已发生变化，已放弃保存，请稍后重试。"));
                    }
                }
            }

            var entry = catalog.GetOrCreateSlotForEmail(email, out slotCreated);
            SaveSnapshotForEntry(firstRead, entry, !hadEmbedded);
            return entry;
        }
    }

    public void SaveSnapshotForEntry(CredentialSnapshot snapshot, AccountEntry entry, bool boundByGoogleUserInfo)
    {
        WindowsCredentialSlot.ValidateSnapshot(snapshot);
        var doc = ParseJsonStrict(snapshot.Blob);
        if (boundByGoogleUserInfo && String.IsNullOrWhiteSpace(GetString(GetDict(doc, "token"), "refresh_token")))
        {
            throw new SwitchError(I18n.T(
                "Credential is missing refresh_token; not saved.",
                "缺少续期凭据（refresh_token），未保存。"));
        }

        SecurityPrimitives.EnsureManagedDataDirectory(dataRoot);
        SecurityPrimitives.EnsurePrivateSubdirectory(vaultDir);

        var record = new Dictionary<string, object>
        {
            { "Version", boundByGoogleUserInfo ? 2 : 1 },
            { "Email", entry.Email },
            { "CapturedUtc", DateTime.UtcNow.ToString("o") },
            { "IdentitySource", boundByGoogleUserInfo ? "GoogleUserInfo" : "EmbeddedLabel" },
            { "Flags", snapshot.Flags },
            { "Type", snapshot.Type },
            { "Persist", snapshot.Persist },
            { "Target", snapshot.Target },
            { "UserName", snapshot.UserName },
            { "Comment", snapshot.Comment },
            { "TargetAlias", snapshot.TargetAlias },
            { "Blob", Convert.ToBase64String(snapshot.Blob) }
        };

        byte[] plain = null;
        byte[] cipher = null;
        try
        {
            plain = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(record));
            cipher = SecurityPrimitives.ProtectBytesVerified(plain, Entropy);
            SecurityPrimitives.WriteAtomicBytes(GetVaultPath(entry.Key), cipher, true);
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(plain);
            SecurityPrimitives.ZeroBytes(cipher);
        }
    }

    public CredentialSnapshot ReadSavedSnapshot(AccountEntry entry, List<AccountEntry> allAccounts, out DateTime? capturedUtc)
    {
        capturedUtc = null;
        string path = GetVaultPath(entry.Key);
        SecurityPrimitives.RejectReparse(path);
        if (!File.Exists(path))
        {
            throw new SwitchError(I18n.F(
                "{0} ({1}) has not been saved yet. Complete first-time sign-in and click 'Save Active'.",
                "{0}（{1}）尚未保存。请先完成首次录入并点「保存当前登录」。", entry.Key, entry.Email));
        }

        byte[] plain = null;
        CredentialSnapshot snapshot = null;
        try
        {
            plain = SecurityPrimitives.UnprotectFile(path, Entropy, MaxVaultFileBytes);
            var rec = ParseJsonStrict(plain);
            int version = GetInt(rec, "Version", -1);
            string target = GetString(rec, "Target");
            int type = GetInt(rec, "Type", -1);
            string recEmail = AccountCatalog.NormalizeEmail(GetString(rec, "Email"));
            string source = GetString(rec, "IdentitySource");

            if ((version != 1 && version != 2)
                || !String.Equals(target, WindowsCredentialSlot.TargetName, StringComparison.Ordinal)
                || type != WindowsCredentialSlot.GenericType
                || !String.Equals(recEmail, entry.Email, StringComparison.OrdinalIgnoreCase))
            {
                throw new SwitchError(I18n.T("Saved record header validation failed.", "保存记录的头部字段校验失败。"));
            }

            if (version == 2 && !String.Equals(source, "GoogleUserInfo", StringComparison.Ordinal))
                throw new SwitchError(I18n.T("Saved record identity source validation failed.", "保存记录的身份来源字段校验失败。"));

            string capturedStr = GetString(rec, "CapturedUtc");
            DateTime parsedTime;
            if (!String.IsNullOrEmpty(capturedStr)
                && DateTime.TryParse(capturedStr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsedTime))
                capturedUtc = parsedTime;
            else
                capturedUtc = File.GetLastWriteTimeUtc(path);

            string b64 = GetString(rec, "Blob");
            if (String.IsNullOrEmpty(b64))
                throw new SwitchError(I18n.T("Saved record is missing credential blob.", "保存记录缺少凭据数据。"));

            snapshot = new CredentialSnapshot
            {
                Flags = GetUInt(rec, "Flags"),
                Type = (uint)type,
                Persist = GetUInt(rec, "Persist"),
                Target = target,
                UserName = GetString(rec, "UserName"),
                Comment = GetString(rec, "Comment"),
                TargetAlias = GetString(rec, "TargetAlias"),
                Blob = Convert.FromBase64String(b64)
            };
            WindowsCredentialSlot.ValidateSnapshot(snapshot);

            string blobEmail, diag;
            if (!TryResolveEmailOffline(snapshot, allAccounts, out blobEmail, out diag)
                || !String.Equals(blobEmail, entry.Email, StringComparison.OrdinalIgnoreCase))
            {
                throw new SwitchError(I18n.T(
                    "Inner credential identity does not match this slot's email.",
                    "保存记录中的凭据身份与该槽位邮箱不符。"));
            }

            return snapshot;
        }
        catch (SwitchError)
        {
            if (snapshot != null) snapshot.Dispose();
            throw;
        }
        catch (Exception)
        {
            if (snapshot != null) snapshot.Dispose();
            throw new SwitchError(I18n.T(
                "Saved backup could not be decrypted or is corrupted. Sign in again and re-save.",
                "账号记录无法解密或格式受损，未切换；可在应用内重新登录并保存。"));
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(plain);
        }
    }

    public List<AccountSlotStatus> InspectAllSlots(List<AccountEntry> accounts, string currentEmail)
    {
        var result = new List<AccountSlotStatus>();
        foreach (var entry in accounts)
        {
            string path = GetVaultPath(entry.Key);
            var item = new AccountSlotStatus
            {
                Entry = entry,
                IsCurrent = !String.IsNullOrEmpty(currentEmail)
                    && String.Equals(entry.Email, currentEmail, StringComparison.OrdinalIgnoreCase)
            };
            if (!File.Exists(path))
            {
                item.VaultState = SlotVaultState.NotSaved;
                item.VaultNote = I18n.T("Not saved · Enroll first", "未保存 · 待首次录入");
            }
            else
            {
                DateTime? savedUtc;
                try
                {
                    using (var snap = ReadSavedSnapshot(entry, accounts, out savedUtc))
                    {
                        item.VaultState = SlotVaultState.Verified;
                        item.SavedUtc = savedUtc ?? File.GetLastWriteTimeUtc(path);
                        item.VaultNote = I18n.T("Verified", "已验证");
                    }
                }
                catch (SwitchError ex)
                {
                    item.VaultState = SlotVaultState.CorruptOrUnreadable;
                    item.SavedUtc = File.GetLastWriteTimeUtc(path);
                    item.VaultNote = ex.Message;
                }
            }
            result.Add(item);
        }
        return result;
    }

    private void AssertSlotMatchesExpected(CredentialSnapshot expected, string mismatchMessage)
    {
        using (var live = slot.Read())
        {
            bool matches = expected == null ? live == null : (live != null && live.BlobEquals(expected));
            if (!matches)
                throw new SwitchError(mismatchMessage);
        }
    }

    /// <summary>
    /// Strictly offline switch: never calls Google UserInfo automatically. If the outgoing
    /// active credential cannot be identified offline, aborts before writing anything.
    /// </summary>
    public AntigravitySwitchReceipt SwitchTo(string targetKey, Action assertIdle, CancellationToken token)
    {
        assertIdle();
        AssertAuthCompatibility();
        var accounts = catalog.LoadStrictForWrite();
        var targetEntry = catalog.FindByKey(accounts, targetKey);
        if (targetEntry == null)
            throw new SwitchError(I18n.T("Target account slot does not exist.", "目标账号槽位不存在。"));

        CredentialSnapshot desired = null;
        CredentialSnapshot before = null;
        CredentialSnapshot readback = null;
        string txId = Guid.NewGuid().ToString("N");
        bool createdBackup = false;
        try
        {
            DateTime? ignored;
            desired = ReadSavedSnapshot(targetEntry, accounts, out ignored);

            before = slot.Read();
            AccountEntry sourceEntry = null;
            if (before != null)
            {
                bool hadEmbedded = HasEmbeddedIdentity(before.Blob);
                // Strictly offline identification: never send OAuth Bearer tokens silently during switch!
                string sourceEmail = ResolveEmail(before, accounts, false, null, token);
                bool autoCreated;
                sourceEntry = catalog.GetOrCreateSlotForEmail(sourceEmail, out autoCreated);
                SaveSnapshotForEntry(before, sourceEntry, !hadEmbedded);
                if (autoCreated) accounts = catalog.LoadStrictForWrite();
            }

            desired.Dispose();
            desired = ReadSavedSnapshot(targetEntry, accounts, out ignored);

            if (before != null && sourceEntry != null && !before.BlobEquals(desired))
            {
                WriteLastSwitchBackup(txId, sourceEntry, targetEntry, before, desired.ComputeBlobSha256Hex());
                createdBackup = true;
            }

            // Final idle gate + fresh slot comparison right before writing
            assertIdle();
            AssertSlotMatchesExpected(before, I18n.T(
                "Active credential changed externally before writing; switch aborted to avoid overwriting newer tokens.",
                "写入前检测到活动凭据已被外部修改，已停止切换以避免覆盖新登录。"));

            slot.Write(desired);
            readback = slot.Read();
            if (readback == null || !readback.BlobEquals(desired))
                throw new SwitchError(I18n.T("Read-back verification failed after writing credential.", "凭据写入后回读校验不一致。"));

            catalog.RecordLastSwitched(targetEntry.Key);
            byte[] writtenCopy = new byte[desired.Blob.Length];
            Buffer.BlockCopy(desired.Blob, 0, writtenCopy, 0, desired.Blob.Length);
            return new AntigravitySwitchReceipt
            {
                WrittenBlob = writtenCopy,
                TransactionId = txId,
                CreatedBackup = createdBackup
            };
        }
        finally
        {
            if (desired != null) desired.Dispose();
            if (before != null) before.Dispose();
            if (readback != null) readback.Dispose();
        }
    }

    public bool TryRollbackAfterLaunchFailure(AntigravitySwitchReceipt receipt, Action assertIdle)
    {
        if (receipt == null || !receipt.CreatedBackup || receipt.WrittenBlob == null || !HasLastSwitch) return false;
        assertIdle();
        string currentSha = ComputeActiveSlotFingerprint();
        var meta = DescribeLastSwitch(currentSha);
        if (meta == null || !String.Equals(meta.TransactionId, receipt.TransactionId, StringComparison.Ordinal))
            return false;

        using (var current = slot.Read())
        {
            if (current == null || !SecurityPrimitives.BytesEqual(current.Blob, receipt.WrittenBlob))
                return false;
        }
        RestoreLastSwitch(assertIdle);
        return true;
    }

    public LastSwitchBackup DescribeLastSwitch(string currentBlobSha256)
    {
        if (!HasLastSwitch) return null;
        byte[] plain = null;
        byte[] prevBlob = null;
        try
        {
            plain = SecurityPrimitives.UnprotectFile(lastSwitchPath, Entropy, MaxVaultFileBytes);
            var rec = ParseJsonStrict(plain);
            string prevB64 = GetString(rec, "PreviousBlob");
            string prevSha = "";
            if (!String.IsNullOrEmpty(prevB64))
            {
                prevBlob = Convert.FromBase64String(prevB64);
                prevSha = SecurityPrimitives.ComputeSha256Hex(prevBlob);
            }
            string writtenSha = GetString(rec, "WrittenBlobSha256") ?? "";
            return new LastSwitchBackup
            {
                TransactionId = GetString(rec, "TransactionId"),
                SourceKey = GetString(rec, "SourceKey"),
                SourceEmail = GetString(rec, "SourceEmail"),
                TargetKey = GetString(rec, "TargetKey"),
                TargetEmail = GetString(rec, "TargetEmail"),
                WrittenBlobSha256 = writtenSha,
                SwitchedUtc = GetString(rec, "SwitchedUtc"),
                TargetMatchesCurrent = !String.IsNullOrEmpty(writtenSha)
                    && String.Equals(writtenSha, currentBlobSha256, StringComparison.OrdinalIgnoreCase),
                SourceMatchesCurrent = !String.IsNullOrEmpty(prevSha)
                    && String.Equals(prevSha, currentBlobSha256, StringComparison.OrdinalIgnoreCase)
            };
        }
        catch { return null; }
        finally
        {
            SecurityPrimitives.ZeroBytes(plain);
            SecurityPrimitives.ZeroBytes(prevBlob);
        }
    }

    public void RestoreLastSwitch(Action assertIdle)
    {
        assertIdle();
        AssertAuthCompatibility();
        if (!HasLastSwitch)
            throw new SwitchError(I18n.T("No rollback backup is available.", "没有可撤回的切换记录。"));

        byte[] plain = null;
        CredentialSnapshot previous = null;
        CredentialSnapshot expectedLive = null;
        try
        {
            plain = SecurityPrimitives.UnprotectFile(lastSwitchPath, Entropy, MaxVaultFileBytes);
            var rec = ParseJsonStrict(plain);
            string writtenSha = GetString(rec, "WrittenBlobSha256") ?? "";
            previous = new CredentialSnapshot
            {
                Flags = GetUInt(rec, "Flags"),
                Type = GetUInt(rec, "Type"),
                Persist = GetUInt(rec, "Persist"),
                Target = GetString(rec, "Target"),
                UserName = GetString(rec, "UserName"),
                Comment = GetString(rec, "Comment"),
                TargetAlias = GetString(rec, "TargetAlias"),
                Blob = Convert.FromBase64String(GetString(rec, "PreviousBlob"))
            };
            WindowsCredentialSlot.ValidateSnapshot(previous);

            expectedLive = slot.Read();
            if (expectedLive == null)
            {
                throw new SwitchError(I18n.T(
                    "Active credential slot was cleared externally after the last switch. Rollback aborted; click Dismiss or switch to any saved slot.",
                    "切换后活动凭据槽已被外部清空，已停止撤回以尊重当前状态；可点「忽略」或直接切换任意已保存槽位。"));
            }
            string currentSha = expectedLive.ComputeBlobSha256Hex();
            if (!String.Equals(currentSha, writtenSha, StringComparison.OrdinalIgnoreCase)
                && !expectedLive.BlobEquals(previous))
            {
                throw new SwitchError(I18n.T(
                    "The active credential was refreshed or modified externally after the last switch. Rollback refused to avoid clobbering newer tokens.",
                    "当前凭据在切换后已被刷新或外部修改，为防止覆盖最新登录已停止撤回。可点「忽略」清除提示或直接切换任意账号。"));
            }

            assertIdle();
            AssertSlotMatchesExpected(expectedLive, I18n.T(
                "Active credential changed before rollback write; aborted.",
                "撤回写入前活动凭据再次变化，已停止撤回。"));

            slot.Write(previous);
            using (var check = slot.Read())
            {
                if (check == null || !check.BlobEquals(previous))
                    throw new SwitchError(I18n.T("Read-back verification failed after rollback.", "撤回写入后回读不一致，已保留备份记录。"));
            }
            DismissLastSwitch();
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(plain);
            if (previous != null) previous.Dispose();
            if (expectedLive != null) expectedLive.Dispose();
        }
    }

    public void DismissLastSwitch()
    {
        if (!HasLastSwitch) return;
        SecurityPrimitives.RejectReparse(lastSwitchPath);
        File.Delete(lastSwitchPath);
    }

    /// <summary>
    /// Fail-closed deletion: validates catalog strictly and matches expected email BEFORE
    /// staging & removing the encrypted backup. Restores backup if catalog update fails.
    /// </summary>
    public void DeleteSlotAndBackup(string key, string expectedEmail = null)
    {
        var accounts = catalog.LoadStrictForWrite();
        var entry = catalog.FindByKey(accounts, key);
        if (entry == null)
            throw new SwitchError(I18n.T("Account slot not found.", "未找到指定账号槽位。"));
        if (!String.IsNullOrEmpty(expectedEmail)
            && !String.Equals(entry.Email, AccountCatalog.NormalizeEmail(expectedEmail), StringComparison.OrdinalIgnoreCase))
        {
            throw new SwitchError(I18n.T(
                "Slot email changed since confirmation; deletion aborted.",
                "确认期间槽位绑定邮箱已变化，已停止删除。"));
        }

        string path = GetVaultPath(key);
        SecurityPrimitives.RejectReparse(path);
        string staged = null;
        if (File.Exists(path))
        {
            staged = path + ".deleting-" + Guid.NewGuid().ToString("N");
            File.Move(path, staged);
        }

        try
        {
            catalog.RemoveSlot(key);
            if (staged != null && File.Exists(staged))
                File.Delete(staged);
        }
        catch
        {
            if (staged != null && File.Exists(staged) && !File.Exists(path))
            {
                try { File.Move(staged, path); }
                catch { }
            }
            throw;
        }
    }

    /// <summary>
    /// Strictly offline backup + slot clear before launching Antigravity for new account sign-in.
    /// Never clears or overwrites a third-party credential written concurrently.
    /// </summary>
    public void PrepareEnrollment(Action assertIdle, Action launchApp, CancellationToken token)
    {
        assertIdle();
        AssertAuthCompatibility();
        var accounts = catalog.LoadStrictForWrite();
        CredentialSnapshot before = null;
        bool cleared = false;
        try
        {
            before = slot.Read();
            if (before != null)
            {
                bool hadEmbedded = HasEmbeddedIdentity(before.Blob);
                string email = ResolveEmail(before, accounts, false, null, token);
                bool autoCreated;
                var entry = catalog.GetOrCreateSlotForEmail(email, out autoCreated);
                SaveSnapshotForEntry(before, entry, !hadEmbedded);
            }

            assertIdle();
            AssertSlotMatchesExpected(before, I18n.T(
                "Active credential changed externally before clearing; enrollment aborted safely.",
                "清空活动槽前检测到凭据被外部修改，已安全停止首次录入。"));

            slot.ClearAntigravityOnly();
            cleared = true;
            using (var check = slot.Read())
            {
                if (check != null)
                    throw new SwitchError(I18n.T("Active credential slot was not empty after clearing.", "活动凭据槽清空后回读仍非空。"));
            }
            launchApp();
        }
        catch
        {
            if (cleared && before != null)
            {
                try
                {
                    assertIdle();
                    // Only restore our previous credential if the slot is STILL empty; NEVER clobber a new third-party login!
                    using (var live = slot.Read())
                    {
                        if (live == null)
                            slot.Write(before);
                    }
                }
                catch { }
            }
            throw;
        }
        finally
        {
            if (before != null) before.Dispose();
        }
    }

    private void WriteLastSwitchBackup(string transactionId, AccountEntry source, AccountEntry target,
        CredentialSnapshot previous, string writtenSha)
    {
        var rec = new Dictionary<string, object>
        {
            { "TransactionId", transactionId },
            { "SourceKey", source.Key },
            { "SourceEmail", source.Email },
            { "TargetKey", target.Key },
            { "TargetEmail", target.Email },
            { "WrittenBlobSha256", writtenSha },
            { "SwitchedUtc", DateTime.UtcNow.ToString("o") },
            { "Flags", previous.Flags },
            { "Type", previous.Type },
            { "Persist", previous.Persist },
            { "Target", previous.Target },
            { "UserName", previous.UserName },
            { "Comment", previous.Comment },
            { "TargetAlias", previous.TargetAlias },
            { "PreviousBlob", Convert.ToBase64String(previous.Blob) }
        };
        byte[] plain = null;
        byte[] cipher = null;
        try
        {
            plain = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(rec));
            cipher = SecurityPrimitives.ProtectBytesVerified(plain, Entropy);
            SecurityPrimitives.WriteAtomicBytes(lastSwitchPath, cipher, true);
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(plain);
            SecurityPrimitives.ZeroBytes(cipher);
        }
    }

    private static bool HasEmbeddedIdentity(byte[] blob)
    {
        var doc = ParseJsonStrict(blob);
        if (!String.IsNullOrWhiteSpace(GetString(doc, "id_token_email"))) return true;
        if (!String.IsNullOrWhiteSpace(GetString(doc, "id_token"))) return true;
        if (!String.IsNullOrWhiteSpace(GetString(GetDict(doc, "token"), "id_token"))) return true;
        return false;
    }

    private static string TryExtractJwtEmail(Dictionary<string, object> doc)
    {
        string jwt = GetString(doc, "id_token");
        if (String.IsNullOrWhiteSpace(jwt))
            jwt = GetString(GetDict(doc, "token"), "id_token");
        if (String.IsNullOrWhiteSpace(jwt)) return null;

        var parts = jwt.Split('.');
        if (parts.Length != 3)
            throw new SwitchError(I18n.T("Embedded ID token format is corrupted.", "凭据中的本地 ID Token 格式损坏，已停止操作。"));
        string p = parts[1].Replace('-', '+').Replace('_', '/');
        p = p.PadRight(p.Length + ((4 - (p.Length % 4)) % 4), '=');
        byte[] decoded = Convert.FromBase64String(p);
        try
        {
            var claims = ParseJsonStrict(decoded);
            string email = AccountCatalog.NormalizeEmail(GetString(claims, "email"));
            if (String.IsNullOrEmpty(email))
                throw new SwitchError(I18n.T("Embedded ID token is missing the email claim.", "本地 ID Token 缺少邮箱字段，已停止操作。"));
            return email;
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(decoded);
        }
    }

    internal static Dictionary<string, object> ParseJsonStrict(byte[] utf8)
    {
        try
        {
            string text = Encoding.UTF8.GetString(utf8);
            var doc = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
            if (doc == null) throw new SwitchError(I18n.T("Invalid JSON credential payload.", "JSON 凭据数据结构无效。"));
            return doc;
        }
        catch (SwitchError) { throw; }
        catch (Exception)
        {
            throw new SwitchError(I18n.T(
                "Malformed JSON credential payload (raw content redacted).",
                "JSON 凭据格式损坏（已隐藏原始内容）。"));
        }
    }

    private static string GetString(Dictionary<string, object> map, string key)
    {
        object val;
        return map != null && map.TryGetValue(key, out val) ? val as string : null;
    }

    private static Dictionary<string, object> GetDict(Dictionary<string, object> map, string key)
    {
        object val;
        return map != null && map.TryGetValue(key, out val) ? val as Dictionary<string, object> : null;
    }

    private static int GetInt(Dictionary<string, object> map, string key, int fallback)
    {
        object val;
        int n;
        if (map != null && map.TryGetValue(key, out val) && val != null
            && Int32.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
            return n;
        return fallback;
    }

    private static uint GetUInt(Dictionary<string, object> map, string key)
    {
        object val;
        uint n;
        if (map != null && map.TryGetValue(key, out val) && val != null
            && UInt32.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
            return n;
        return 0;
    }
}
