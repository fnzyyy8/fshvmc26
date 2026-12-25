using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>File satu proyek di VM. Dipisah supaya sinkronisasi bisa diuji tanpa VM.</summary>
public interface IVmFiles
{
    /// <summary>Folder proyek sudah ada dan tidak kosong.</summary>
    Task<bool> HasFiles();
}

public class VmFiles : IVmFiles
{
    readonly SshClient ssh;
    readonly ProjectConfig p;

    public VmFiles(SshClient ssh, ProjectConfig p)
    {
        this.ssh = ssh;
        this.p = p;
    }

    public async Task<bool> HasFiles()
    {
        // Folder yang tidak boleh dibaca tidak dianggap kosong.
        var dir = Shell.Quote(p.VmDir);
        var r = await ssh.Run("if [ ! -e " + dir + " ] && [ ! -L " + dir + " ] || [ -n \"$(find " + dir + " -maxdepth 0 -empty)\" ]; then echo KOSONG; else echo ISI; fi");
        if (!r.Ok)
            throw new Exception("Gagal memeriksa folder di VM: " + r.Message);
        return !r.Out.Contains("KOSONG");
    }

    /// <summary>Folder langsung di bawah home yang tidak kosong.</summary>
    public static async Task<HashSet<string>> UsedFolders(SshClient ssh)
    {
        var home = "/home/" + ssh.User;
        var r = await ssh.Run("find " + Shell.Quote(home) + " -mindepth 1 -maxdepth 1 ! -empty -printf '%f\\n' 2>/dev/null; echo @@END");
        if (!r.Out.Contains("@@END"))
            throw new Exception("Gagal membaca folder di VM: " + r.Message);
        return r.Out.Split('\n').Where(x => x.Length > 0 && x != "@@END").Select(x => home + "/" + x).ToHashSet();
    }
}
