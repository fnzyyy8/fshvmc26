using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>Menyimpan satu ProjectSync untuk tiap proyek.</summary>
public class SyncService : IDisposable
{
    readonly SshClient ssh;
    readonly Action<string> log;
    readonly Dictionary<ProjectConfig, ProjectSync> syncs = new Dictionary<ProjectConfig, ProjectSync>();

    /// <summary>Pengaturan proyek berubah dan perlu disimpan. Dipanggil dari thread lain.</summary>
    public Action Changed = () => { };
    /// <summary>Hanya diganti oleh tes, yang tidak punya VM.</summary>
    public Func<ProjectConfig, IVmFiles> Files = _ => null;

    /// <summary>Dijalankan sebelum file dibandingkan, karena yang dibandingkan adalah waktunya.</summary>
    public Func<Task> Ready = () => Task.CompletedTask;

    public SyncService(SshClient ssh, Action<string> log)
    {
        this.ssh = ssh;
        this.log = log;
    }

    ProjectSync Of(ProjectConfig p)
    {
        if (!syncs.TryGetValue(p, out ProjectSync s))
            syncs[p] = s = new ProjectSync(ssh, p, log, Files(p)) { Claimed = () => Changed() };
        return s;
    }

    /// <summary>Folder VM yang tidak boleh dipakai proyek baru dari folder Windows ini. Folder bekas proyek yang sama tetap boleh.</summary>
    public async Task<Func<string, bool>> TakenFolders(string windowsDir)
    {
        var used = await VmFiles.UsedFolders(ssh);
        return dir => used.Contains(dir) && !SyncRecord.Load(SyncRecord.PathFor(ssh.DataDir, dir)).IsFrom(windowsDir);
    }

    public string StateOf(ProjectConfig p) => syncs.TryGetValue(p, out ProjectSync s) ? s.State : p.AutoSync ? T.WaitingForVm : T.ManualSync;

    public Task<SyncResult> Full(ProjectConfig p, bool force)
    {
        var s = Of(p);
        return Task.Run(async () =>
        {
            await Ready();
            return await s.Full(force);
        });
    }

    /// <summary>Memastikan isi VM sama dengan Windows sebelum perintah docker berjalan.</summary>
    public Task<SyncResult> Flush(ProjectConfig p, System.Threading.CancellationToken ct = default)
    {
        var s = Of(p);
        return Task.Run(async () =>
        {
            await Ready();
            return await s.Flush(ct);
        });
    }

    /// <summary>File yang dihapus di VM dalam jumlah besar dan menunggu jawaban pengguna.</summary>
    public IReadOnlyList<string> Waiting(ProjectConfig p) => syncs.TryGetValue(p, out ProjectSync s) ? s.Waiting : new string[0];
    public void Answer(ProjectConfig p, IReadOnlyList<string> files, bool remove) => Of(p).Answer(files, remove);
    public string LastConflict(ProjectConfig p) => syncs.TryGetValue(p, out ProjectSync s) ? s.LastConflict : "";

    public Task<List<(string Folder, long Kb)>> Dependencies(ProjectConfig p)
    {
        var s = Of(p);
        return Task.Run(() => s.Dependencies());
    }

    public Task<(int Copied, int Same, Dictionary<string, string> Skipped)> CopyDependencies(ProjectConfig p, IReadOnlyList<string> folders, System.Threading.CancellationToken ct)
    {
        var s = Of(p);
        return Task.Run(() => s.CopyDependencies(folders, ct));
    }

    /// <summary>Mengirim perubahan file sejak panggilan terakhir.</summary>
    public Task Pump(ProjectConfig p)
    {
        var s = Of(p);
        s.Watch();
        return Task.Run(async () =>
        {
            await Ready();
            await s.Pump();
        });
    }

    public void Drop(ProjectConfig p) { if (syncs.Remove(p, out ProjectSync s)) s.Dispose(); }

    public void Dispose()
    {
        foreach (var s in syncs.Values)
            s.Dispose();
        syncs.Clear();
    }
}
