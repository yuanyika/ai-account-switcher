using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows;

internal sealed class SwitchError : Exception
{
    public SwitchError(string message) : base(message) { }
}

internal static class SecurityPrimitives
{
    public const string VaultMarkerFileName = ".ai-switcher-vault";

    public static void RejectReparse(string path)
    {
        if (String.IsNullOrWhiteSpace(path)) return;
        for (string part = Path.GetFullPath(path); !String.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
        {
            try
            {
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new SwitchError(I18n.T(
                        "Symlink or directory junction detected. Operation aborted for safety.",
                        "检测到符号链接或目录联接，已停止操作以保护凭据安全。"));
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    public static SecurityIdentifier CurrentUserSid()
    {
        using (var id = WindowsIdentity.GetCurrent())
            return id.User;
    }

    public static bool IsOwnedByCurrentUserOrSystem(string path)
    {
        try
        {
            SecurityIdentifier owner;
            if (Directory.Exists(path))
                owner = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            else if (File.Exists(path))
                owner = new FileInfo(path).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            else
                return true;

            if (owner == null) return false;
            var system = new SecurityIdentifier("S-1-5-18");
            using (var id = WindowsIdentity.GetCurrent())
            {
                if (id.User != null && owner.Equals(id.User)) return true;
                // Elevated processes create objects owned by TokenOwner (e.g. BUILTIN\Administrators)
                if (id.Owner != null && owner.Equals(id.Owner)) return true;
                return owner.Equals(system);
            }
        }
        catch
        {
            return false;
        }
    }

    public static DirectorySecurity CreatePrivateDirectoryAcl()
    {
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        acl.AddAccessRule(new FileSystemAccessRule(CurrentUserSid(), FileSystemRights.FullControl,
            inherit, PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-5-18"),
            FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        return acl;
    }

    public static FileSecurity CreatePrivateFileAcl()
    {
        var acl = new FileSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(CurrentUserSid(), FileSystemRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-5-18"),
            FileSystemRights.FullControl, AccessControlType.Allow));
        return acl;
    }

    /// <summary>
    /// Ensures a dedicated switcher data directory exists with a private ACL without ever
    /// clobbering permissions on an unrelated existing non-empty folder.
    /// </summary>
    public static void EnsureManagedDataDirectory(string dirPath)
    {
        string full = Path.GetFullPath(dirPath);
        RejectReparse(full);
        string marker = Path.Combine(full, VaultMarkerFileName);

        if (!Directory.Exists(full))
        {
            Directory.CreateDirectory(full, CreatePrivateDirectoryAcl());
            RejectReparse(full);
            new DirectoryInfo(full).SetAccessControl(CreatePrivateDirectoryAcl());
            WriteMarker(marker);
            return;
        }

        bool hasMarker = File.Exists(marker);
        if (!hasMarker)
        {
            bool isEmpty = !Directory.EnumerateFileSystemEntries(full).Any();
            if (!isEmpty)
            {
                // Allow upgrading an existing directory that only contains known switcher files owned by current user
                string[] allowedNames = new[] { "settings.json", "accounts.json", "ui-meta.json", "recovery.dpapi", "last-switch.dpapi", "vault" };
                bool onlySwitcherEntries = Directory.EnumerateFileSystemEntries(full).All(p =>
                {
                    string name = Path.GetFileName(p);
                    return allowedNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                        || name.EndsWith(".dpapi", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("temporary-", StringComparison.OrdinalIgnoreCase);
                });
                if (!onlySwitcherEntries || !IsOwnedByCurrentUserOrSystem(full))
                {
                    throw new SwitchError(I18n.T(
                        "Target data directory is non-empty and not recognized as a dedicated switcher vault. Choose a new or empty folder for --data-dir.",
                        "目标数据目录非空且不是专用切换器目录。请为 --data-dir 指定新建或空目录，避免误改现有目录权限。"));
                }
            }
            if (!IsOwnedByCurrentUserOrSystem(full))
            {
                throw new SwitchError(I18n.T(
                    "Target data directory is not owned by the current Windows user; refusing to trust or modify it.",
                    "目标数据目录不属于当前 Windows 用户，已拒绝信任或修改其权限。"));
            }
            new DirectoryInfo(full).SetAccessControl(CreatePrivateDirectoryAcl());
            WriteMarker(marker);
            return;
        }

        if (!IsOwnedByCurrentUserOrSystem(full))
        {
            throw new SwitchError(I18n.T(
                "Vault directory owner mismatch; refusing to access.",
                "凭据库目录所有者校验失败，已拒绝访问。"));
        }
        new DirectoryInfo(full).SetAccessControl(CreatePrivateDirectoryAcl());
    }

    public static void EnsurePrivateSubdirectory(string dirPath)
    {
        string full = Path.GetFullPath(dirPath);
        RejectReparse(full);
        if (!Directory.Exists(full))
            Directory.CreateDirectory(full, CreatePrivateDirectoryAcl());
        RejectReparse(full);
        if (!IsOwnedByCurrentUserOrSystem(full))
        {
            throw new SwitchError(I18n.T(
                "Vault subdirectory owner mismatch; refusing to modify.",
                "凭据库子目录所有者校验失败，已拒绝修改。"));
        }
        new DirectoryInfo(full).SetAccessControl(CreatePrivateDirectoryAcl());
    }

    private static void WriteMarker(string markerPath)
    {
        if (File.Exists(markerPath)) return;
        byte[] content = Encoding.UTF8.GetBytes("ai-account-switcher-vault-v1\n");
        using (var fs = new FileStream(markerPath, FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
            1024, FileOptions.WriteThrough, CreatePrivateFileAcl()))
        {
            fs.Write(content, 0, content.Length);
            fs.Flush(true);
        }
    }

    public static byte[] ReadBounded(string path, int maxBytes)
    {
        RejectReparse(path);
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            long length = file.Length;
            if (length <= 0 || length > maxBytes)
            {
                throw new SwitchError(I18n.T(
                    "Unexpected file size; refusing to read.",
                    "文件大小异常，已拒绝读取。"));
            }
            var bytes = new byte[(int)length];
            int read = 0;
            while (read < bytes.Length)
            {
                int count = file.Read(bytes, read, bytes.Length - read);
                if (count == 0)
                {
                    ZeroBytes(bytes);
                    throw new SwitchError(I18n.T(
                        "File changed while reading; please retry.",
                        "读取时文件发生变化，请稍后重试。"));
                }
                read += count;
            }
            if (file.ReadByte() != -1)
            {
                ZeroBytes(bytes);
                throw new SwitchError(I18n.T(
                    "File changed while reading; please retry.",
                    "读取时文件发生变化，请稍后重试。"));
            }
            return bytes;
        }
    }

    public static void WriteAtomicBytes(string path, byte[] bytes, bool enforcePrivateAcl = true)
    {
        RejectReparse(path);
        string fullPath = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(fullPath);
        if (!String.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir, CreatePrivateDirectoryAcl());
        if (enforcePrivateAcl && File.Exists(fullPath) && !IsOwnedByCurrentUserOrSystem(fullPath))
        {
            throw new SwitchError(I18n.T(
                "Destination credential file is not owned by the current Windows user; write aborted.",
                "目标凭据文件不属于当前 Windows 用户，已停止写入。"));
        }

        string temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
                4096, FileOptions.WriteThrough, CreatePrivateFileAcl()))
            {
                file.Write(bytes, 0, bytes.Length);
                file.Flush(true);
            }
            RejectReparse(fullPath);
            if (File.Exists(fullPath)) File.Replace(temporary, fullPath, null);
            else File.Move(temporary, fullPath);

            if (enforcePrivateAcl)
            {
                RejectReparse(fullPath);
                File.SetAccessControl(fullPath, CreatePrivateFileAcl());
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); }
                catch { }
            }
        }
    }

    public static void DeleteDirectorySafely(string directory)
    {
        foreach (string child in Directory.EnumerateFileSystemEntries(directory))
        {
            FileAttributes attributes = File.GetAttributes(child);
            bool link = (attributes & FileAttributes.ReparsePoint) != 0;
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (link) Directory.Delete(child);
                else DeleteDirectorySafely(child);
            }
            else
            {
                File.Delete(child);
            }
        }
        Directory.Delete(directory);
    }

    public static byte[] ProtectBytesVerified(byte[] plain, byte[] entropy)
    {
        byte[] cipher = ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser);
        byte[] roundtrip = null;
        try
        {
            roundtrip = ProtectedData.Unprotect(cipher, entropy, DataProtectionScope.CurrentUser);
            if (!BytesEqual(plain, roundtrip))
            {
                throw new SwitchError(I18n.T(
                    "Local DPAPI encryption round-trip verification failed. Save aborted.",
                    "本机 DPAPI 加密回读校验失败，本次保存已停止。"));
            }
            return cipher;
        }
        catch
        {
            ZeroBytes(cipher);
            throw;
        }
        finally
        {
            ZeroBytes(roundtrip);
        }
    }

    public static byte[] UnprotectBytes(byte[] cipher, byte[] entropy)
    {
        return ProtectedData.Unprotect(cipher, entropy, DataProtectionScope.CurrentUser);
    }

    public static byte[] UnprotectFile(string path, byte[] entropy, int maxBytes)
    {
        byte[] cipher = ReadBounded(path, maxBytes);
        try
        {
            return UnprotectBytes(cipher, entropy);
        }
        finally
        {
            ZeroBytes(cipher);
        }
    }

    public static bool BytesEqual(byte[] a, byte[] b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Length != b.Length) return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++) diff |= (a[i] ^ b[i]);
        return diff == 0;
    }

    public static void ZeroBytes(byte[] bytes)
    {
        if (bytes != null) Array.Clear(bytes, 0, bytes.Length);
    }

    public static string ComputeSha256Hex(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return "";
        using (var sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(bytes);
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }
    }

    public static string TryGetCliOption(string[] args, string flag)
    {
        if (args == null || String.IsNullOrEmpty(flag)) return null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i] ?? "";
            if (String.Equals(arg, flag, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                return args[i + 1];
            string prefix = flag + "=";
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return arg.Substring(prefix.Length);
        }
        return null;
    }

    public static string CleanShortText(string value, int maxLen)
    {
        string trimmed = (value ?? "").Trim();
        if (trimmed.Length == 0) return null;
        return trimmed.Length > maxLen ? trimmed.Substring(0, maxLen) : trimmed;
    }
}

internal static class SingleInstanceHost
{
    public static void Run(string appKey, string runningTitle, string runningMessage,
        Func<Window> createWindow, Action<Window> onWakeup)
    {
        string sid = SecurityPrimitives.CurrentUserSid().Value;
        string mutexName = @"Local\" + appKey + "-" + sid;
        string wakeName = @"Local\" + appKey + "-Wakeup-" + sid;

        using (var gate = new Mutex(false, mutexName))
        {
            bool acquired = false;
            try
            {
                try { acquired = gate.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }

                if (!acquired)
                {
                    try
                    {
                        using (var wake = EventWaitHandle.OpenExisting(wakeName))
                        {
                            wake.Set();
                            return;
                        }
                    }
                    catch (WaitHandleCannotBeOpenedException)
                    {
                        MessageBox.Show(runningMessage, runningTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }
                }

                using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, wakeName))
                using (var stop = new ManualResetEventSlim(false))
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var window = createWindow();

                    var listener = new Thread(() =>
                    {
                        WaitHandle[] handles = { wake, stop.WaitHandle };
                        while (WaitHandle.WaitAny(handles) == 0)
                        {
                            try
                            {
                                window.Dispatcher.BeginInvoke(new Action(() => onWakeup(window)));
                            }
                            catch { }
                        }
                    });
                    listener.IsBackground = true;
                    listener.Start();

                    try
                    {
                        app.Run(window);
                    }
                    finally
                    {
                        stop.Set();
                    }
                }
            }
            finally
            {
                if (acquired)
                {
                    try { gate.ReleaseMutex(); }
                    catch { }
                }
            }
        }
    }
}
