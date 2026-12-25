using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>Kunci SSH milik laptop ini. Dibuat di sini, jadi tidak pernah sama dengan laptop lain.</summary>
public class VmIdentity
{
    static readonly string KeyGen = Path.Combine(Path.GetDirectoryName(SshClient.SshExe), "ssh-keygen.exe");

    /// <returns>Kunci publiknya. Kunci yang sudah ada dipakai lagi dan tidak pernah ditimpa, karena VM hanya mengenali kunci itu.</returns>
    public async Task<string> Create(string keyPath)
    {
        if (File.Exists(keyPath))
        {
            var old = await Run("-y -P \"\" -f \"" + keyPath + "\"");
            if (!old.Ok)
                throw new Exception("Kunci VM " + keyPath + " tidak bisa dibaca: " + old.Message.TrimEnd('.') + ". Kembalikan file itu dari cadangan. Tanpa kunci itu, VM yang sudah ada tidak bisa dibuka.");
            return old.Out.Trim();
        }
        var dir = Path.GetDirectoryName(Path.GetFullPath(keyPath));
        Directory.CreateDirectory(dir);
        var work = Path.Combine(dir, "kunci-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        OnlyMe(work);
        try
        {
            var tmp = Path.Combine(work, "kunci");
            // Komentar bawaannya memuat nama pengguna dan nama laptop.
            var r = await Run("-q -t ed25519 -N \"\" -C vm-control -f \"" + tmp + "\"");
            if (!r.Ok)
                throw new Exception("Kunci VM tidak bisa dibuat: " + r.Message.TrimEnd('.') + ". Coba lagi.");
            var security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(tmp).SetAccessControl(security);
            var key = File.ReadAllText(tmp + ".pub").Trim();
            File.Move(tmp + ".pub", keyPath + ".pub", true);
            File.Move(tmp, keyPath); // terakhir: kunci yang ada berarti sudah lengkap
            return key;
        }
        finally { Directory.Delete(work, true); }
    }

    static Task<CmdResult> Run(string arguments) => ProcessRunner.Exec(KeyGen, arguments, 60000, null, CancellationToken.None);

    /// <summary>Folder sementara yang sejak awal tertutup, supaya kuncinya tidak sempat terbaca akun lain.</summary>
    static void OnlyMe(string dir)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(dir).Create(security);
    }
}
