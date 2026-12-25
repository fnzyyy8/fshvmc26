using System;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>Memberi tahu begitu ada container yang menyala atau mati, tanpa menunggu pengecekan berkala.</summary>
public class DockerEvents : IDisposable
{
    /// <summary>Satu perintah compose menghasilkan banyak kejadian. Semuanya cukup memicu satu pembaruan.</summary>
    public const int GatherMs = 500;
    const string Command = "docker events --filter type=container --filter event=start --filter event=die --format '{{.Action}} {{.Actor.Attributes.name}}'";

    readonly SshClient ssh;
    readonly Func<Task> changed;
    readonly object sync = new object();
    LogStream stream;
    bool pending, running, disposed;

    /// <param name="changed">Dipanggil dari thread lain. Tidak pernah berjalan dua kali bersamaan.</param>
    public DockerEvents(SshClient ssh, Func<Task> changed)
    {
        this.ssh = ssh;
        this.changed = changed;
    }

    /// <summary>Menyambung jika belum tersambung atau sudah putus.</summary>
    public void Ensure()
    {
        lock (sync)
        {
            if (disposed || stream != null && !stream.Ended)
                return;
            stream?.Dispose();
            stream = new LogStream(ssh, Command, Receive);
        }
    }

    internal async void Receive(string line)
    {
        if (!line.StartsWith("start ") && !line.StartsWith("die "))
            return; // pesan ssh
        lock (sync)
        {
            pending = true;
            if (running || disposed)
                return;
            running = true;
        }
        while (true)
        {
            await Task.Delay(GatherMs).ConfigureAwait(false);
            lock (sync)
                pending = false;
            await changed().ConfigureAwait(false);
            lock (sync)
                if (!pending || disposed)
                {
                    running = false;
                    return;
                }
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            stream?.Dispose();
        }
    }
}
