using System;
using System.Runtime.InteropServices;

internal sealed class CredentialSnapshot : IDisposable
{
    public uint Flags;
    public uint Type;
    public uint Persist;
    public string Target;
    public string UserName;
    public string Comment;
    public string TargetAlias;
    public byte[] Blob;

    public CredentialSnapshot Clone()
    {
        byte[] copy = null;
        if (Blob != null)
        {
            copy = new byte[Blob.Length];
            Buffer.BlockCopy(Blob, 0, copy, 0, Blob.Length);
        }
        return new CredentialSnapshot
        {
            Flags = Flags,
            Type = Type,
            Persist = Persist,
            Target = Target,
            UserName = UserName,
            Comment = Comment,
            TargetAlias = TargetAlias,
            Blob = copy
        };
    }

    public string ComputeBlobSha256Hex()
    {
        return SecurityPrimitives.ComputeSha256Hex(Blob);
    }

    public bool BlobEquals(CredentialSnapshot other)
    {
        if (other == null) return false;
        return SecurityPrimitives.BytesEqual(Blob, other.Blob);
    }

    public void Dispose()
    {
        if (Blob != null)
        {
            Array.Clear(Blob, 0, Blob.Length);
            Blob = null;
        }
    }
}

internal interface ICredentialSlot
{
    CredentialSnapshot Read();
    void Write(CredentialSnapshot snapshot);
    void ClearAntigravityOnly();
}

internal sealed class WindowsCredentialSlot : ICredentialSlot
{
    public const string TargetName = "gemini:antigravity";
    public const uint GenericType = 1;
    public const int MaxBlobBytes = 2560;
    private const int ErrorNotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    public static void ValidateSnapshot(CredentialSnapshot snapshot)
    {
        if (snapshot == null)
            throw new SwitchError(I18n.T("Credential snapshot is null; write rejected.", "凭据对象为空，已拒绝写入。"));
        if (!String.Equals(snapshot.Target, TargetName, StringComparison.Ordinal) || snapshot.Type != GenericType)
        {
            throw new SwitchError(I18n.T(
                "Credential target mismatch (only gemini:antigravity is permitted); write rejected.",
                "凭据目标不匹配（仅允许 gemini:antigravity），已拒绝写入。"));
        }
        if (snapshot.Blob == null || snapshot.Blob.Length == 0 || snapshot.Blob.Length > MaxBlobBytes)
        {
            throw new SwitchError(I18n.T(
                "Credential blob size is outside the allowed range (1–2560 bytes); write rejected.",
                "凭据字节长度超出允许范围（1–2560 字节），已拒绝写入。"));
        }
        if (snapshot.Persist < 1 || snapshot.Persist > 3)
        {
            throw new SwitchError(I18n.T(
                "Unsupported credential persistence mode; write rejected.",
                "凭据持久化类型不受支持，已拒绝写入。"));
        }
    }

    public CredentialSnapshot Read()
    {
        IntPtr ptr;
        if (!CredRead(TargetName, GenericType, 0, out ptr))
        {
            int code = Marshal.GetLastWin32Error();
            if (code == ErrorNotFound) return null;
            throw new SwitchError(I18n.F(
                "Failed to read Windows Credential Manager slot (Win32 error {0}).",
                "无法读取 Windows 凭据槽（错误码 {0}）。", code));
        }

        IntPtr nativeBlobPtr = IntPtr.Zero;
        int nativeBlobLen = 0;
        try
        {
            var native = (NativeCredential)Marshal.PtrToStructure(ptr, typeof(NativeCredential));
            if (native.AttributeCount != 0)
            {
                throw new SwitchError(I18n.T(
                    "Unsupported credential extended attributes detected; active credential left untouched.",
                    "检测到不支持的凭据扩展属性，已保留原凭据未改动。"));
            }
            if (native.CredentialBlobSize == 0 || native.CredentialBlobSize > MaxBlobBytes)
            {
                throw new SwitchError(I18n.F(
                    "Unexpected active credential size ({0} bytes); operation aborted.",
                    "活动凭据大小异常（{0} 字节），已停止操作。", native.CredentialBlobSize));
            }
            if (native.CredentialBlob == IntPtr.Zero)
            {
                throw new SwitchError(I18n.T(
                    "Windows credential blob pointer was null for non-zero size; operation aborted.",
                    "Windows 凭据数据指针异常为空，已停止操作。"));
            }

            nativeBlobPtr = native.CredentialBlob;
            nativeBlobLen = (int)native.CredentialBlobSize;
            var data = new byte[nativeBlobLen];
            Marshal.Copy(nativeBlobPtr, data, 0, nativeBlobLen);

            return new CredentialSnapshot
            {
                Flags = native.Flags,
                Type = native.Type,
                Persist = native.Persist,
                Target = native.TargetName,
                UserName = native.UserName,
                Comment = native.Comment,
                TargetAlias = native.TargetAlias,
                Blob = data
            };
        }
        finally
        {
            if (nativeBlobPtr != IntPtr.Zero && nativeBlobLen > 0)
            {
                for (int i = 0; i < nativeBlobLen; i++)
                    Marshal.WriteByte(nativeBlobPtr, i, 0);
            }
            CredFree(ptr);
        }
    }

    public void Write(CredentialSnapshot snapshot)
    {
        ValidateSnapshot(snapshot);
        IntPtr ptr = Marshal.AllocHGlobal(snapshot.Blob.Length);
        try
        {
            Marshal.Copy(snapshot.Blob, 0, ptr, snapshot.Blob.Length);
            var native = new NativeCredential
            {
                Flags = snapshot.Flags,
                Type = GenericType,
                TargetName = TargetName,
                Comment = snapshot.Comment,
                Persist = snapshot.Persist,
                TargetAlias = snapshot.TargetAlias,
                UserName = snapshot.UserName,
                CredentialBlob = ptr,
                CredentialBlobSize = (uint)snapshot.Blob.Length
            };
            if (!CredWrite(ref native, 0))
            {
                throw new SwitchError(I18n.F(
                    "Failed to write Windows Credential Manager slot (Win32 error {0}).",
                    "无法写入 Windows 凭据槽（错误码 {0}）。", Marshal.GetLastWin32Error()));
            }
        }
        finally
        {
            for (int i = 0; i < snapshot.Blob.Length; i++) Marshal.WriteByte(ptr, i, 0);
            Marshal.FreeHGlobal(ptr);
        }
    }

    public void ClearAntigravityOnly()
    {
        if (!CredDelete(TargetName, GenericType, 0))
        {
            int code = Marshal.GetLastWin32Error();
            if (code != ErrorNotFound)
            {
                throw new SwitchError(I18n.F(
                    "Failed to clear active Windows credential slot (Win32 error {0}).",
                    "无法清空 Windows 活动凭据槽（错误码 {0}）。", code));
            }
        }
    }
}
