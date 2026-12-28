using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace VmControl;

/// <summary>Tautan folder yang boleh dibuat akun Windows biasa. Symlink butuh admin atau Mode Pengembang.</summary>
public static class Junction
{
    /// <summary>Tujuan tautannya, atau null jika path ini bukan tautan.</summary>
    public static string TargetOf(string path)
    {
        var d = new DirectoryInfo(path);
        return d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0 || d.LinkTarget != null ? d.LinkTarget ?? "" : null;
    }

    /// <param name="target">Path lengkap folder yang sudah ada.</param>
    public static unsafe void Create(string path, string target)
    {
        Directory.CreateDirectory(path);
        try
        {
            string real = @"\??\" + target;
            byte[] a = Encoding.Unicode.GetBytes(real), b = Encoding.Unicode.GetBytes(target);
            var data = new byte[16 + a.Length + 2 + b.Length + 2]; // REPARSE_DATA_BUFFER untuk mount point
            BinaryPrimitives.WriteUInt32LittleEndian(data, PInvoke.IO_REPARSE_TAG_MOUNT_POINT);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), checked((ushort)(data.Length - 8)));
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)a.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)(a.Length + 2));
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)b.Length);
            a.CopyTo(data, 16);
            b.CopyTo(data, 16 + a.Length + 2);
            using var h = PInvoke.CreateFile(@"\\?\" + path, GENERIC_WRITE, FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS, null);
            if (h.IsInvalid)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            uint got;
            fixed (byte* p = data)
                if (!PInvoke.DeviceIoControl((HANDLE)h.DangerousGetHandle(), PInvoke.FSCTL_SET_REPARSE_POINT, p, (uint)data.Length, null, 0, &got, null))
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        catch (Exception e) when (e is Win32Exception || e is OverflowException)
        {
            Directory.Delete(path);
            throw new IOException(e.Message, e);
        }
    }

    const uint GENERIC_WRITE = 0x40000000;
}
