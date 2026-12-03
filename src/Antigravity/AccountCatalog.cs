using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class AccountEntry
{
    public string Key { get; set; }
    public string Email { get; set; }
    public string Alias { get; set; }
    public string StatusTag { get; set; }
    public string LastSwitchedUtc { get; set; }
    public bool Hidden { get; set; }
}

internal sealed class AccountCatalogFile
{
    public int SchemaVersion { get; set; }
    public List<AccountEntry> Accounts { get; set; }
}

internal sealed class AccountCatalog
{
    private const int MaxCatalogBytes = 512 * 1024;
    private static readonly Regex KeyPattern = new Regex(@"\A(?:Slot|Account|Pro)([1-9][0-9]*)\z", RegexOptions.Compiled);
    private static readonly Regex EmailPattern = new Regex(@"\A[^@\s]+@[^@\s]+\.[^@\s]+\z", RegexOptions.Compiled);

    private readonly string dataRoot;
    private readonly string catalogPath;

    public AccountCatalog(string rootDirectory)
    {
        dataRoot = Path.GetFullPath(rootDirectory);
        catalogPath = Path.Combine(dataRoot, "accounts.json");
    }

    public string CatalogPath { get { return catalogPath; } }
    public DateTime CatalogWriteUtc { get { return File.Exists(catalogPath) ? File.GetLastWriteTimeUtc(catalogPath) : DateTime.MinValue; } }

    public static bool IsValidKey(string key)
    {
        return !String.IsNullOrEmpty(key) && KeyPattern.IsMatch(key);
    }

    public static string NormalizeEmail(string email)
    {
        return (email ?? "").Trim().ToLowerInvariant();
    }

    public static bool IsValidEmail(string email)
    {
        string norm = NormalizeEmail(email);
        return norm.Length > 3 && norm.Length <= 160 && EmailPattern.IsMatch(norm);
    }

    public List<AccountEntry> LoadAll(out string corruptionError)
    {
        corruptionError = null;
        if (!File.Exists(catalogPath))
            return new List<AccountEntry>();

        try
        {
            SecurityPrimitives.RejectReparse(catalogPath);
            string json = Encoding.UTF8.GetString(SecurityPrimitives.ReadBounded(catalogPath, MaxCatalogBytes));
            var parsed = new JavaScriptSerializer().Deserialize<AccountCatalogFile>(json);
            if (parsed == null || parsed.Accounts == null)
            {
                corruptionError = I18n.T(
                    "Account catalog accounts.json is corrupted; write operations are paused for safety.",
                    "账号目录配置 accounts.json 损坏，已暂停写操作以保护数据。");
                return new List<AccountEntry>();
            }

            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<AccountEntry>();

            foreach (var item in parsed.Accounts)
            {
                if (item == null || !IsValidKey(item.Key) || !IsValidEmail(item.Email))
                {
                    corruptionError = I18n.T(
                        "Account catalog contains an invalid slot key or email; write operations are paused.",
                        "账号目录配置存在无效槽位标识或邮箱格式，已暂停写操作。");
                    return new List<AccountEntry>();
                }
                string normEmail = NormalizeEmail(item.Email);
                if (!seenKeys.Add(item.Key) || !seenEmails.Add(normEmail))
                {
                    corruptionError = I18n.T(
                        "Account catalog contains duplicate slots or emails; write operations are paused.",
                        "账号目录配置存在重复的槽位或邮箱，已暂停写操作。");
                    return new List<AccountEntry>();
                }

                list.Add(new AccountEntry
                {
                    Key = item.Key,
                    Email = normEmail,
                    Alias = SecurityPrimitives.CleanShortText(item.Alias, 24),
                    StatusTag = SecurityPrimitives.CleanShortText(item.StatusTag, 16),
                    LastSwitchedUtc = item.LastSwitchedUtc,
                    Hidden = item.Hidden
                });
            }

            return SortBySlotNumber(list);
        }
        catch (SwitchError ex)
        {
            corruptionError = ex.Message;
            return new List<AccountEntry>();
        }
        catch (Exception)
        {
            corruptionError = I18n.T(
                "Unable to parse accounts.json; write operations are paused.",
                "无法解析 accounts.json（文件可能损坏），已暂停写操作。");
            return new List<AccountEntry>();
        }
    }

    public List<AccountEntry> LoadStrictForWrite()
    {
        string err;
        var list = LoadAll(out err);
        if (!String.IsNullOrEmpty(err))
            throw new SwitchError(err);
        return list;
    }

    public AccountEntry FindByKey(List<AccountEntry> accounts, string key)
    {
        return accounts.FirstOrDefault(a => String.Equals(a.Key, key, StringComparison.Ordinal));
    }

    public AccountEntry FindByEmail(List<AccountEntry> accounts, string email)
    {
        string norm = NormalizeEmail(email);
        if (String.IsNullOrEmpty(norm)) return null;
        return accounts.FirstOrDefault(a => String.Equals(a.Email, norm, StringComparison.OrdinalIgnoreCase));
    }

    public AccountEntry AddSlot(string email, string alias)
    {
        string norm = NormalizeEmail(email);
        if (!IsValidEmail(norm))
            throw new SwitchError(I18n.T("Please enter a valid Google email address.", "请输入有效的 Google 邮箱地址。"));

        var list = LoadStrictForWrite();
        var existing = FindByEmail(list, norm);
        if (existing != null)
        {
            if (existing.Hidden)
            {
                throw new SwitchError(I18n.F(
                    "This email already exists in hidden slot {0}. Restore it from 'Hidden' instead of creating a duplicate.",
                    "该邮箱已绑定在隐藏槽位 {0}，请通过「已隐藏」恢复显示，无需重复创建。", existing.Key));
            }
            throw new SwitchError(I18n.F(
                "This email already exists in slot {0}.",
                "该邮箱已存在于槽位 {0}。", existing.Key));
        }

        var added = CreateNextEntry(list, norm, alias);
        list.Add(added);
        SaveAll(list);
        return added;
    }

    public AccountEntry GetOrCreateSlotForEmail(string email, out bool created)
    {
        created = false;
        string norm = NormalizeEmail(email);
        if (!IsValidEmail(norm))
            throw new SwitchError(I18n.T("Resolved email address is invalid.", "识别到的邮箱地址无效。"));

        var list = LoadStrictForWrite();
        var existing = FindByEmail(list, norm);
        if (existing != null)
        {
            if (existing.Hidden)
            {
                existing.Hidden = false;
                SaveAll(list);
            }
            return existing;
        }

        var added = CreateNextEntry(list, norm, null);
        list.Add(added);
        SaveAll(list);
        created = true;
        return added;
    }

    public void UpdateMetadata(string key, string alias, string statusTag)
    {
        var list = LoadStrictForWrite();
        var entry = FindByKey(list, key);
        if (entry == null) throw new SwitchError(I18n.T("Account slot not found.", "未找到指定账号槽位。"));
        entry.Alias = SecurityPrimitives.CleanShortText(alias, 24);
        entry.StatusTag = SecurityPrimitives.CleanShortText(statusTag, 16);
        SaveAll(list);
    }

    public void SetHidden(string key, bool hidden)
    {
        var list = LoadStrictForWrite();
        var entry = FindByKey(list, key);
        if (entry == null) throw new SwitchError(I18n.T("Account slot not found.", "未找到指定账号槽位。"));
        entry.Hidden = hidden;
        SaveAll(list);
    }

    public void RemoveSlot(string key)
    {
        var list = LoadStrictForWrite();
        int removed = list.RemoveAll(a => String.Equals(a.Key, key, StringComparison.Ordinal));
        if (removed > 0) SaveAll(list);
    }

    public void RecordLastSwitched(string key)
    {
        try
        {
            var list = LoadStrictForWrite();
            var entry = FindByKey(list, key);
            if (entry == null) return;
            entry.LastSwitchedUtc = DateTime.UtcNow.ToString("o");
            SaveAll(list);
        }
        catch { }
    }

    private void SaveAll(List<AccountEntry> list)
    {
        SecurityPrimitives.EnsureManagedDataDirectory(dataRoot);
        var payload = new AccountCatalogFile
        {
            SchemaVersion = 1,
            Accounts = SortBySlotNumber(list)
        };
        string json = new JavaScriptSerializer().Serialize(payload);
        SecurityPrimitives.WriteAtomicBytes(catalogPath, Encoding.UTF8.GetBytes(json), true);
    }

    private static AccountEntry CreateNextEntry(List<AccountEntry> existing, string normalizedEmail, string alias)
    {
        int maxNum = 0;
        foreach (var item in existing)
        {
            int n = ExtractSlotNumber(item.Key);
            if (n != Int32.MaxValue && n > maxNum) maxNum = n;
        }
        return new AccountEntry
        {
            Key = "Slot" + (maxNum + 1),
            Email = normalizedEmail,
            Alias = SecurityPrimitives.CleanShortText(alias, 24),
            StatusTag = null,
            Hidden = false
        };
    }

    private static int ExtractSlotNumber(string key)
    {
        if (String.IsNullOrEmpty(key)) return Int32.MaxValue;
        var match = KeyPattern.Match(key);
        int n;
        return match.Success && Int32.TryParse(match.Groups[1].Value, out n) ? n : Int32.MaxValue;
    }

    private static List<AccountEntry> SortBySlotNumber(List<AccountEntry> list)
    {
        return list.OrderBy(a => ExtractSlotNumber(a.Key))
            .ThenBy(a => a.Key, StringComparer.Ordinal).ToList();
    }
}
