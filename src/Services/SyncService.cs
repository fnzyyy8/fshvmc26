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

    public SyncService(SshClient ssh, Action<string> log)
    {
        this.ssh = ssh;
        this.log = log;
    }

    ProjectSync Of(ProjectConfig p)
    {
        if (!syncs.TryGetValue(p, out ProjectSync s))
            syncs[p] = s = new ProjectSync(ssh, p, log);
        return s;
    }

    public string StateOf(ProjectConfig p) => syncs.TryGetValue(p, out ProjectSync s) ? s.State : p.AutoSync ? "Menunggu VM" : "Manual";

    public Task<SyncResult> Full(ProjectConfig p, bool force)
    {
        var s = Of(p);
        return Task.Run(() => s.Full(force));
    }

    /// <summary>Memastikan isi VM sama dengan Windows sebelum perintah docker berjalan.</summary>
    public Task<SyncResult> Flush(ProjectConfig p, System.Threading.CancellationToken ct = default)
    {
        var s = Of(p);
        return Task.Run(() => s.Flush(ct));
    }

    /// <summary>Ukuran salinan pertama.</summary>
    public Task<(int Files, long Bytes)> Measure(ProjectConfig p)
    {
        var s = Of(p);
        return Task.Run(() => s.Measure());
    }

    /// <summary>Mengirim perubahan file sejak panggilan terakhir.</summary>
    public Task Pump(ProjectConfig p)
    {
        var s = Of(p);
        s.Watch();
        return Task.Run(() => s.Pump());
    }

    public void Drop(ProjectConfig p) { if (syncs.Remove(p, out ProjectSync s)) s.Dispose(); }

    public void Dispose()
    {
        foreach (var s in syncs.Values)
            s.Dispose();
        syncs.Clear();
    }
}
