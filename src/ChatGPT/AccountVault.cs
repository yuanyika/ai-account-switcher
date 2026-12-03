// Adapted from Gerson369/chatgpt-codex-switch (MIT). See LICENSE and NOTICE.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class Account
{
    public string Key;
    public string Email;
    public string AccountId;
    public string Plan;
    public long? AccessTokenExpiresUnix;

    public string ShortId
    {
        get { return String.IsNullOrEmpty(Key) || Key.Length < 8 ? "" : Key.Substring(0, 8); }
    }

    public bool IsAccessTokenExpired
    {
        get
        {
            if (!AccessTokenExpiresUnix.HasValue) return false;
            return DateTimeOffset.FromUnixTimeSeconds(AccessTokenExpiresUnix.Value) <= DateTimeOffset.UtcNow.AddMinutes(2);
        }
    }

    public string PlanKind
    {
        get
        {
            string plan = (Plan ?? "").Trim().ToLowerInvariant();
            if (plan == "plus") return "plus";
            if (plan == "pro") return "pro";
            if (plan == "free") return "free";
            if (plan == "go") return "go";
            if (plan == "team" || plan == "business" || plan.StartsWith("self_serve_business_", StringComparison.Ordinal))
                return "business";
            if (plan == "enterprise") return "enterprise";
            if (plan == "edu") return "edu";
            return "other";
        }
    }

    public override string ToString()
    {
        return Email + " · " + WorkspaceLabel;
    }

    public string WorkspaceLabel
    {
        get
        {
            string plan = (Plan ?? "").Trim().ToLowerInvariant();
            if (plan == "plus") return I18n.T("Personal Plus", "个人 Plus");
            if (plan == "team" || plan == "business" || plan.StartsWith("self_serve_business_", StringComparison.Ordinal))
                return I18n.T("Team Workspace (Business) · ", "团队工作区（Business） · ") + ShortId;
            if (plan == "enterprise") return I18n.T("Enterprise Workspace · ", "企业工作区 · ") + ShortId;
            if (plan == "edu") return I18n.T("Education Workspace · ", "教育工作区 · ") + ShortId;
            if (plan == "free") return I18n.T("Personal Free", "个人 Free");
            if (plan == "go") return I18n.T("Personal Go", "个人 Go");
            if (plan == "pro") return I18n.T("Personal Pro", "个人 Pro");
            return String.IsNullOrEmpty(plan)
                ? I18n.T("Workspace · ", "未识别工作区 · ") + ShortId
                : I18n.T("Plan ", "套餐 ") + Plan + " · " + ShortId;
        }
    }

    public string BadgeLabel
    {
        get
        {
            string plan = (Plan ?? "").Trim().ToLowerInvariant();
            if (plan == "plus") return I18n.T("Personal Plus", "个人 Plus");
            if (plan == "team" || plan == "business" || plan.StartsWith("self_serve_business_", StringComparison.Ordinal))
                return I18n.T("Business · ", "团队 Business · ") + ShortId;
            if (plan == "enterprise") return I18n.T("Enterprise · ", "企业版 · ") + ShortId;
            if (plan == "edu") return I18n.T("Edu · ", "教育版 · ") + ShortId;
            if (plan == "free") return I18n.T("Personal Free", "个人 Free");
            if (plan == "go") return I18n.T("Personal Go", "个人 Go");
            if (plan == "pro") return I18n.T("Personal Pro", "个人 Pro");
            return String.IsNullOrEmpty(plan) ? I18n.T("Workspace · ", "工作区 · ") + ShortId : Plan + " · " + ShortId;
        }
    }

    internal static Dictionary<string, object> Json(string json)
    {
        try
        {
            var map = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            if (map == null)
                throw new SwitchError(I18n.T("Invalid JSON payload.", "JSON 数据格式无效。"));
            return map;
        }
        catch (SwitchError) { throw; }
        catch (Exception)
        {
            throw new SwitchError(I18n.T("Malformed JSON payload (details redacted).", "JSON 数据格式损坏（已省略原始片段）。"));
        }
    }

    internal static string Value(Dictionary<string, object> map, string key)
    {
        object value;
        return map != null && map.TryGetValue(key, out value) ? value as string : null;
    }

    internal static long? LongValue(Dictionary<string, object> map, string key)
    {
        object value;
        long parsed;
        if (map != null && map.TryGetValue(key, out value) && value != null
            && Int64.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            return parsed;
        return null;
    }

    internal static Dictionary<string, object> Dictionary(Dictionary<string, object> map, string key)
    {
        object value;
        return map != null && map.TryGetValue(key, out value) ? value as Dictionary<string, object> : null;
    }

    internal static Dictionary<string, object> Tokens(byte[] data)
    {
        var doc = Json(Encoding.UTF8.GetString(data));
        var mode = Value(doc, "auth_mode");
        if (mode != null && mode != "chatgpt")
            throw new FormatException();
        var tokens = Dictionary(doc, "tokens");
        foreach (string field in new[] { "id_token", "access_token", "refresh_token", "account_id" })
            if (String.IsNullOrWhiteSpace(Value(tokens, field)))
                throw new FormatException();
        return tokens;
    }

    private static Dictionary<string, object> Claims(string token)
    {
        var fields = token.Split('.');
        if (fields.Length != 3) throw new FormatException();
        string payload = fields[1].Replace('-', '+').Replace('_', '/');
        byte[] decoded = Convert.FromBase64String(payload.PadRight((payload.Length + 3) / 4 * 4, '='));
        try
        {
            return Json(Encoding.UTF8.GetString(decoded));
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(decoded);
        }
    }

    public static Account Parse(byte[] data)
    {
        try
        {
            var tokens = Tokens(data);
            var idClaims = Claims(Value(tokens, "id_token"));
            var apiClaims = Claims(Value(tokens, "access_token"));
            var idAuth = Dictionary(idClaims, "https://api.openai.com/auth");
            var apiAuth = Dictionary(apiClaims, "https://api.openai.com/auth");
            string email = Value(idClaims, "email") ?? Value(Dictionary(apiClaims, "https://api.openai.com/profile"), "email");
            string accountId = Value(tokens, "account_id");
            string user = Value(idAuth, "chatgpt_user_id") ?? Value(apiAuth, "chatgpt_user_id") ?? Value(idClaims, "sub");
            if (String.IsNullOrWhiteSpace(email) || String.IsNullOrWhiteSpace(user))
                throw new FormatException();

            long? exp = LongValue(apiClaims, "exp");
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(accountId + "\n" + user));
                return new Account
                {
                    Key = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant(),
                    Email = email,
                    AccountId = accountId,
                    Plan = Value(apiAuth, "chatgpt_plan_type") ?? Value(idAuth, "chatgpt_plan_type"),
                    AccessTokenExpiresUnix = exp
                };
            }
        }
        catch (Exception ex)
        {
            if (ex is OutOfMemoryException) throw;
            throw new SwitchError(I18n.T(
                "Unable to parse the current ChatGPT auth file. Please check your login state in the official client.",
                "无法识别当前 ChatGPT 文件登录。请在官方客户端确认账号与登录状态。"));
        }
    }
}

internal sealed class QuotaWindowInfo
{
    public string Label { get; set; }
    public double RemainingPercent { get; set; }
    public int WindowMinutes { get; set; }
    public long? ResetsAtUnix { get; set; }

    public string DisplayLabel
    {
        get
        {
            if (WindowMinutes == 10080) return I18n.T("Weekly Quota", "周额度");
            if (WindowMinutes > 0 && WindowMinutes % 60 == 0)
            {
                int hrs = WindowMinutes / 60;
                return I18n.F("{0}h Quota", "{0} 小时额度", hrs);
            }
            if (WindowMinutes > 0) return I18n.F("{0}m Quota", "{0} 分钟额度", WindowMinutes);
            return String.IsNullOrEmpty(Label) ? I18n.T("Quota", "额度") : Label;
        }
    }

    public string FormatResetTime()
    {
        if (!ResetsAtUnix.HasValue || ResetsAtUnix.Value <= 0 || ResetsAtUnix.Value > 253402300799) return "";
        var local = DateTimeOffset.FromUnixTimeSeconds(ResetsAtUnix.Value).ToLocalTime();
        var now = DateTimeOffset.Now;
        if (local.Date == now.Date)
            return I18n.F("Resets today {0}", "今天 {0} 重置", local.ToString("HH:mm"));
        if (local.Date == now.Date.AddDays(1))
            return I18n.F("Resets tomorrow {0}", "明天 {0} 重置", local.ToString("HH:mm"));
        return I18n.F("Resets {0}", "{0} 重置", local.ToString("MM-dd HH:mm"));
    }
}

internal sealed class QuotaSnapshot
{
    public QuotaWindowInfo Primary { get; set; }
    public QuotaWindowInfo Secondary { get; set; }
    public long FetchedAtUnix { get; set; }
    public string Note { get; set; }

    public bool HasWindows
    {
        get { return Primary != null || Secondary != null; }
    }

    public string FormatFetchedTime()
    {
        if (FetchedAtUnix <= 0) return "";
        var local = DateTimeOffset.FromUnixTimeSeconds(FetchedAtUnix).ToLocalTime();
        var now = DateTimeOffset.Now;
        if (local.Date == now.Date)
            return I18n.F("Updated {0}", "更新于 {0}", local.ToString("HH:mm"));
        return I18n.F("Updated {0}", "更新于 {0}", local.ToString("MM-dd HH:mm"));
    }
}

internal sealed class AccountMetadata
{
    public string Alias { get; set; }
    public QuotaSnapshot LastQuota { get; set; }
}

internal sealed class PendingSwitch
{
    public string Source;
    public string SourceKey;
    public string Target;
    public string TargetKey;
    public bool TargetMatches;
    public bool SourceMatches;
    public string RecordId;
}

internal sealed class ChatGptSwitchReceipt : IDisposable
{
    public byte[] WrittenBytes;
    public string TransactionId;
    public bool CreatedRecovery;

    public void Dispose()
    {
        SecurityPrimitives.ZeroBytes(WrittenBytes);
        WrittenBytes = null;
    }
}

internal sealed class AccountVault
{
    private const int MaxAuth = 1024 * 1024;
    private const int MaxArchiveFiles = 10;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AIAccountSwitcher.ChatGPT.v1");
    private readonly string root;
    private readonly string recovery;
    private readonly string metadataPath;
    public readonly string ActivePath;

    public AccountVault(string directory, string home)
    {
        root = Path.GetFullPath(directory);
        ActivePath = Path.Combine(Path.GetFullPath(home), "auth.json");
        recovery = Path.Combine(root, "recovery.dpapi");
        metadataPath = Path.Combine(root, "ui-meta.json");
    }

    public bool HasRecovery { get { return File.Exists(recovery); } }
    public DateTime RecoveryWriteUtc { get { return File.Exists(recovery) ? File.GetLastWriteTimeUtc(recovery) : DateTime.MinValue; } }
    public string RootDirectory { get { return root; } }

    public string CreateWorkDirectory()
    {
        SecurityPrimitives.EnsureManagedDataDirectory(root);
        string path = Path.Combine(root, "temporary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path, SecurityPrimitives.CreatePrivateDirectoryAcl());
        return path;
    }

    public void RemoveWorkDirectory(string path)
    {
        string full = Path.GetFullPath(path);
        if (!String.Equals(root, Path.GetDirectoryName(full), StringComparison.OrdinalIgnoreCase)
            || !Regex.IsMatch(Path.GetFileName(full), @"\Atemporary-[a-f0-9]{32}\z"))
        {
            throw new SwitchError(I18n.T("Temporary directory validation failed.", "临时目录校验失败。"));
        }
        SecurityPrimitives.RejectReparse(full);
        if (Directory.Exists(full)) SecurityPrimitives.DeleteDirectorySafely(full);
    }

    public void CleanupOrphanedWorkDirectories()
    {
        try
        {
            SecurityPrimitives.RejectReparse(root);
            if (!Directory.Exists(root)) return;
            foreach (string dir in Directory.EnumerateDirectories(root, "temporary-*"))
            {
                string name = Path.GetFileName(dir);
                if (!Regex.IsMatch(name, @"\Atemporary-[a-f0-9]{32}\z")) continue;
                try { RemoveWorkDirectory(dir); }
                catch { }
            }
        }
        catch { }
    }

    private string ProfilePath(string key)
    {
        if (!Regex.IsMatch(key ?? "", @"\A[a-f0-9]{64}\z"))
            throw new SwitchError(I18n.T("Invalid account key.", "账号标识无效。"));
        return Path.Combine(root, key + ".dpapi");
    }

    public bool HasSaved(string key)
    {
        if (!Regex.IsMatch(key ?? "", @"\A[a-f0-9]{64}\z")) return false;
        SecurityPrimitives.RejectReparse(root);
        return File.Exists(ProfilePath(key));
    }

    public static byte[] ReadAuth(string path)
    {
        SecurityPrimitives.RejectReparse(path);
        if (!File.Exists(path))
        {
            throw new SwitchError(I18n.T(
                "No local ChatGPT auth.json found. Please sign in with the official client first.",
                "找不到 ChatGPT 文件登录（auth.json）。请先在官方客户端登录。"));
        }
        Exception lastError = null;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                return SecurityPrimitives.ReadBounded(path, MaxAuth);
            }
            catch (IOException ex)
            {
                lastError = ex;
                Thread.Sleep(100);
            }
            catch (SwitchError ex)
            {
                if (attempt < 4 && (ex.Message.Contains("changed") || ex.Message.Contains("发生变化")))
                {
                    lastError = ex;
                    Thread.Sleep(100);
                    continue;
                }
                throw;
            }
        }
        if (lastError is SwitchError) throw lastError;
        throw new SwitchError(I18n.T(
            "Auth file is busy; please retry in a moment.",
            "登录文件正被占用，请稍后重试。"));
    }

    private static bool ReadAuthMatchesExpected(string path, byte[] expected)
    {
        if (expected == null) return !File.Exists(path);
        if (!File.Exists(path)) return false;
        byte[] current = ReadAuth(path);
        try
        {
            return SecurityPrimitives.BytesEqual(expected, current);
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(current);
        }
    }

    public Account Save(byte[] auth)
    {
        Account account = Account.Parse(auth);
        SecurityPrimitives.EnsureManagedDataDirectory(root);
        byte[] encrypted = SecurityPrimitives.ProtectBytesVerified(auth, Entropy);
        try
        {
            SecurityPrimitives.WriteAtomicBytes(ProfilePath(account.Key), encrypted, true);
            return account;
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(encrypted);
        }
    }

    public bool SyncActiveIfSaved(byte[] activeAuth)
    {
        Account account = Account.Parse(activeAuth);
        if (!HasSaved(account.Key)) return false;
        byte[] existing = null;
        try
        {
            existing = Load(account.Key);
            if (SecurityPrimitives.BytesEqual(existing, activeAuth)) return false;
        }
        catch (IOException) { }
        catch (CryptographicException) { }
        catch (UnauthorizedAccessException) { }
        catch (SwitchError) { }
        finally
        {
            SecurityPrimitives.ZeroBytes(existing);
        }
        Save(activeAuth);
        return true;
    }

    public byte[] Load(string key)
    {
        var bytes = SecurityPrimitives.UnprotectFile(ProfilePath(key), Entropy, MaxAuth * 2);
        try
        {
            if (Account.Parse(bytes).Key != key)
            {
                throw new SwitchError(I18n.T(
                    "Saved account identity does not match its vault record.",
                    "保存的账号身份与记录不符。"));
            }
            return bytes;
        }
        catch
        {
            SecurityPrimitives.ZeroBytes(bytes);
            throw;
        }
    }

    public void Delete(string key)
    {
        string path = ProfilePath(key);
        SecurityPrimitives.RejectReparse(path);
        if (File.Exists(path)) File.Delete(path);
        RemoveMetadata(key);
    }

    public List<Account> List(out int unreadable)
    {
        var result = new List<Account>();
        unreadable = 0;
        SecurityPrimitives.RejectReparse(root);
        if (!Directory.Exists(root)) return result;
        foreach (string file in Directory.EnumerateFiles(root, "*.dpapi"))
        {
            string key = Path.GetFileNameWithoutExtension(file);
            if (!Regex.IsMatch(key, @"\A[a-f0-9]{64}\z")) continue;
            byte[] plain = null;
            try
            {
                plain = Load(key);
                result.Add(Account.Parse(plain));
            }
            catch (IOException) { unreadable++; }
            catch (CryptographicException) { unreadable++; }
            catch (UnauthorizedAccessException) { unreadable++; }
            catch (SwitchError) { unreadable++; }
            finally { SecurityPrimitives.ZeroBytes(plain); }
        }
        return result.OrderBy(account => account.Email, StringComparer.OrdinalIgnoreCase)
            .ThenBy(account => account.WorkspaceLabel, StringComparer.Ordinal).ToList();
    }

    public Dictionary<string, AccountMetadata> LoadAllMetadata()
    {
        var result = new Dictionary<string, AccountMetadata>(StringComparer.Ordinal);
        try
        {
            SecurityPrimitives.RejectReparse(metadataPath);
            if (!File.Exists(metadataPath)) return result;
            string json = Encoding.UTF8.GetString(SecurityPrimitives.ReadBounded(metadataPath, 512 * 1024));
            var loaded = new JavaScriptSerializer().Deserialize<Dictionary<string, AccountMetadata>>(json);
            if (loaded != null)
            {
                foreach (var pair in loaded)
                    if (Regex.IsMatch(pair.Key ?? "", @"\A[a-f0-9]{64}\z") && pair.Value != null)
                        result[pair.Key] = pair.Value;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        catch (SwitchError) { }
        return result;
    }

    private void SaveAllMetadata(Dictionary<string, AccountMetadata> map)
    {
        SecurityPrimitives.EnsureManagedDataDirectory(root);
        string json = new JavaScriptSerializer().Serialize(map);
        SecurityPrimitives.WriteAtomicBytes(metadataPath, Encoding.UTF8.GetBytes(json), true);
    }

    public void SetAlias(string key, string alias)
    {
        if (!Regex.IsMatch(key ?? "", @"\A[a-f0-9]{64}\z"))
            throw new SwitchError(I18n.T("Invalid account key.", "账号标识无效。"));
        string clean = SecurityPrimitives.CleanShortText(alias, 32);
        var map = LoadAllMetadata();
        AccountMetadata meta;
        if (!map.TryGetValue(key, out meta) || meta == null)
        {
            meta = new AccountMetadata();
            map[key] = meta;
        }
        meta.Alias = clean;
        SaveAllMetadata(map);
    }

    public void SaveQuotaCache(string key, QuotaSnapshot snapshot)
    {
        if (!Regex.IsMatch(key ?? "", @"\A[a-f0-9]{64}\z")) return;
        try
        {
            var map = LoadAllMetadata();
            AccountMetadata meta;
            if (!map.TryGetValue(key, out meta) || meta == null)
            {
                meta = new AccountMetadata();
                map[key] = meta;
            }
            meta.LastQuota = snapshot;
            SaveAllMetadata(map);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (SwitchError) { }
    }

    private void RemoveMetadata(string key)
    {
        try
        {
            var map = LoadAllMetadata();
            if (map.Remove(key)) SaveAllMetadata(map);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (SwitchError) { }
    }

    private sealed class Transaction
    {
        public string TransactionId { get; set; }
        public string HomeFile { get; set; }
        public string PreviousAuth { get; set; }
        public string Destination { get; set; }
    }

    private Transaction ReadTransaction()
    {
        string recordId;
        return ReadTransaction(out recordId);
    }

    private Transaction ReadTransaction(out string recordId)
    {
        if (!HasRecovery)
            throw new SwitchError(I18n.T("No rollback backup is available.", "没有可撤回的切换备份。"));
        byte[] encrypted = SecurityPrimitives.ReadBounded(recovery, MaxAuth * 2);
        byte[] decoded = null;
        try
        {
            using (var sha = SHA256.Create())
                recordId = Convert.ToBase64String(sha.ComputeHash(encrypted));
            decoded = SecurityPrimitives.UnprotectBytes(encrypted, Entropy);
            Transaction transaction;
            try
            {
                transaction = new JavaScriptSerializer().Deserialize<Transaction>(Encoding.UTF8.GetString(decoded));
            }
            catch
            {
                throw new SwitchError(I18n.T("Recovery record format is corrupted.", "恢复记录格式损坏。"));
            }
            if (transaction == null || !String.Equals(transaction.HomeFile, ActivePath, StringComparison.OrdinalIgnoreCase)
                || !Regex.IsMatch(transaction.Destination ?? "", @"\A[a-f0-9]{64}\z"))
            {
                throw new SwitchError(I18n.T(
                    "Recovery backup does not belong to the current Codex home directory.",
                    "恢复记录不属于当前 Codex 数据目录。"));
            }
            return transaction;
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(encrypted);
            SecurityPrimitives.ZeroBytes(decoded);
        }
    }

    public PendingSwitch DescribePending(string currentKey)
    {
        string recordId;
        var transaction = ReadTransaction(out recordId);
        byte[] prevBytes = Convert.FromBase64String(transaction.PreviousAuth);
        Account source;
        try { source = Account.Parse(prevBytes); }
        finally { SecurityPrimitives.ZeroBytes(prevBytes); }

        string target = I18n.T("Saved workspace · ", "保存的工作区 · ") + transaction.Destination.Substring(0, 8);
        byte[] targetBytes = null;
        try
        {
            targetBytes = Load(transaction.Destination);
            target = Account.Parse(targetBytes).ToString();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (CryptographicException) { }
        catch (SwitchError) { }
        finally { SecurityPrimitives.ZeroBytes(targetBytes); }

        return new PendingSwitch
        {
            Source = source.ToString(),
            SourceKey = source.Key,
            Target = target,
            TargetKey = transaction.Destination,
            TargetMatches = String.Equals(currentKey, transaction.Destination, StringComparison.Ordinal),
            SourceMatches = String.Equals(currentKey, source.Key, StringComparison.Ordinal),
            RecordId = recordId
        };
    }

    private void ArchiveExistingRecoveryIfPresent()
    {
        if (!HasRecovery) return;
        SecurityPrimitives.RejectReparse(recovery);
        string archive = Path.Combine(root, "recovery-archived-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff",
            CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".dpapi");
        File.Move(recovery, archive);
        PruneOldArchives();
    }

    private void PruneOldArchives()
    {
        try
        {
            var archives = Directory.EnumerateFiles(root, "recovery-archived-*.dpapi")
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Skip(MaxArchiveFiles)
                .ToList();
            foreach (var file in archives)
            {
                if ((file.Attributes & FileAttributes.ReparsePoint) == 0)
                    file.Delete();
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public ChatGptSwitchReceipt Switch(string target, Action assertIdle, string expectedSource = null)
    {
        assertIdle();
        byte[] next = Load(target);
        byte[] previous = File.Exists(ActivePath) ? ReadAuth(ActivePath) : null;
        string txId = Guid.NewGuid().ToString("N");
        bool createdRecovery = false;
        try
        {
            string previousKey = previous == null ? null : Account.Parse(previous).Key;
            if (expectedSource != null && previousKey != expectedSource)
                throw new SwitchError(I18n.T("Active login changed; please refresh and retry.", "当前登录已变化，请刷新后重试。"));
            if (previousKey == target)
                throw new SwitchError(I18n.T("This account and workspace is already active.", "当前已经是这个账号和工作区。"));

            SecurityPrimitives.EnsureManagedDataDirectory(root);
            ArchiveExistingRecoveryIfPresent();

            if (previous != null)
            {
                Save(previous);
                var transaction = new Transaction
                {
                    TransactionId = txId,
                    HomeFile = ActivePath,
                    PreviousAuth = Convert.ToBase64String(previous),
                    Destination = target
                };
                byte[] journal = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(transaction));
                byte[] cipher = null;
                try
                {
                    cipher = SecurityPrimitives.ProtectBytesVerified(journal, Entropy);
                    SecurityPrimitives.WriteAtomicBytes(recovery, cipher, true);
                    createdRecovery = true;
                }
                finally
                {
                    SecurityPrimitives.ZeroBytes(journal);
                    SecurityPrimitives.ZeroBytes(cipher);
                }
            }

            assertIdle();
            if (!ReadAuthMatchesExpected(ActivePath, previous))
                throw new SwitchError(I18n.T("Active login changed during switch; aborted.", "当前登录发生变化，已停止切换。"));

            SecurityPrimitives.WriteAtomicBytes(ActivePath, next, true);
            if (!ReadAuthMatchesExpected(ActivePath, next))
            {
                throw new SwitchError(I18n.T(
                    "Read-back verification failed after switch. Encrypted recovery backup was preserved.",
                    "切换后回读校验不一致，已保留加密恢复记录。"));
            }
            byte[] copy = new byte[next.Length];
            Buffer.BlockCopy(next, 0, copy, 0, next.Length);
            return new ChatGptSwitchReceipt
            {
                WrittenBytes = copy,
                TransactionId = txId,
                CreatedRecovery = createdRecovery
            };
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(next);
            SecurityPrimitives.ZeroBytes(previous);
        }
    }

    public bool RollbackIfLaunchFailed(ChatGptSwitchReceipt receipt, Action assertIdle)
    {
        if (receipt == null || !receipt.CreatedRecovery || receipt.WrittenBytes == null || !HasRecovery) return false;
        assertIdle();
        var transaction = ReadTransaction();
        if (!String.Equals(transaction.TransactionId, receipt.TransactionId, StringComparison.Ordinal))
            return false;

        if (!ReadAuthMatchesExpected(ActivePath, receipt.WrittenBytes))
            return false;

        byte[] previous = Convert.FromBase64String(transaction.PreviousAuth);
        try
        {
            SecurityPrimitives.WriteAtomicBytes(ActivePath, previous, true);
            if (!ReadAuthMatchesExpected(ActivePath, previous))
            {
                throw new SwitchError(I18n.T(
                    "Read-back verification failed after automatic rollback. Recovery backup preserved.",
                    "自动回退后回读不一致，已保留加密恢复记录。"));
            }
            SecurityPrimitives.RejectReparse(recovery);
            File.Delete(recovery);
            return true;
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(previous);
        }
    }

    public void DismissRecovery()
    {
        if (!HasRecovery) return;
        SecurityPrimitives.RejectReparse(recovery);
        File.Delete(recovery);
    }

    public void Restore(Action assertIdle)
    {
        assertIdle();
        var transaction = ReadTransaction();
        byte[] previous = Convert.FromBase64String(transaction.PreviousAuth);
        byte[] current = null;
        try
        {
            string previousKey = Account.Parse(previous).Key;
            SecurityPrimitives.RejectReparse(ActivePath);
            current = File.Exists(ActivePath) ? ReadAuth(ActivePath) : null;
            string currentKey = current == null ? null : Account.Parse(current).Key;
            if (currentKey != previousKey)
            {
                if (current != null)
                {
                    try { Save(current); }
                    catch (SwitchError) { }
                }
                assertIdle();
                SecurityPrimitives.RejectReparse(ActivePath);
                if (!ReadAuthMatchesExpected(ActivePath, current))
                    throw new SwitchError(I18n.T("Active login changed again; rollback aborted.", "登录状态再次发生变化，已停止撤回。"));
                SecurityPrimitives.WriteAtomicBytes(ActivePath, previous, true);
                if (!ReadAuthMatchesExpected(ActivePath, previous))
                {
                    throw new SwitchError(I18n.T(
                        "Read-back verification failed after rollback. Recovery backup preserved.",
                        "撤回后回读不一致，已保留加密恢复记录。"));
                }
            }
            SecurityPrimitives.RejectReparse(recovery);
            File.Delete(recovery);
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(previous);
            SecurityPrimitives.ZeroBytes(current);
        }
    }
}
