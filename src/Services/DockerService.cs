using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

public enum ComposeCommand { Up, Build, Stop, Restart, Down }
public enum ContainerCommand { Start, Stop, Restart, Remove }

/// <summary>Satu-satunya tempat perintah docker disusun dan dijalankan.</summary>
public class DockerService
{
    readonly SshClient ssh;
    public DockerService(SshClient ssh) { this.ssh = ssh; }

    // ---------- proyek ----------

    /// <summary>Teks sesudah "docker compose".</summary>
    public static string Arguments(ComposeCommand command)
    {
        return command switch
        {
            ComposeCommand.Up => "up -d",
            ComposeCommand.Build => "up -d --build",
            ComposeCommand.Stop => "stop",
            ComposeCommand.Restart => "restart",
            ComposeCommand.Down => "down",
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
    }

    /// <summary>File tambahan dari PortKeeper untuk proyek ini, dan file compose yang mendahuluinya. null jika tidak ada. Isian keduanya: perintahnya membuat container.</summary>
    public Func<ProjectConfig, bool, (PortFile File, ComposeSet Set)?> Ports = (_, _) => null;

    string Compose(ProjectConfig p, string arguments, bool creating = false) => Ports(p, creating) is var (file, set)
        ? "cd " + Shell.Quote(p.VmDir) + " && " + file.Script + " && COMPOSE_FILE=" + Shell.Quote(string.Join(":", set.Files.Append(file.Path))) + " COMPOSE_PATH_SEPARATOR=: docker compose " + arguments
        : ComposeScript(p, arguments);

    public static string ComposeScript(ProjectConfig p, string arguments)
    {
        var files = string.Join("", ProjectConfig.Split(p.ComposeFiles).Select(x => " -f " + Shell.Quote(x)));
        return "cd " + Shell.Quote(p.VmDir) + " && docker compose" + files + " " + arguments;
    }

    public Task Compose(ProjectConfig p, ComposeCommand command, Action<string> onLine, CancellationToken ct, int? timeoutSec = null)
    {
        // Up dan build bisa mengunduh image dan memasang dependensi.
        bool slow = command == ComposeCommand.Up || command == ComposeCommand.Build;
        return ssh.Stream(Compose(p, Arguments(command), slow), false, timeoutSec ?? (slow ? 7200 : 600), onLine, ct);
    }

    public LogStream Logs(ProjectConfig p, Action<string> onLine) => new LogStream(ssh, Compose(p, "logs -f --tail 200 --no-color"), onLine);

    // ---------- container ----------

    public static string Script(ContainerCommand command, string container)
    {
        var verb = command switch
        {
            ContainerCommand.Start => "start",
            ContainerCommand.Stop => "stop",
            ContainerCommand.Restart => "restart",
            ContainerCommand.Remove => "rm -f",
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        return "docker " + verb + " " + Safe(container);
    }

    public Task Run(ContainerCommand command, string container, Action<string> onLine, CancellationToken ct) =>
        ssh.Stream(Script(command, container), false, 300, onLine, ct);

    public LogStream Logs(string container, Action<string> onLine) => new LogStream(ssh, "docker logs -f --tail 1000 " + Safe(container), onLine);

    public async Task<List<InfoRow>> Inspect(string container)
    {
        var r = await ssh.Run("docker inspect " + Safe(container), 40);
        if (!r.Ok)
            throw new Exception(r.Message);
        return await Task.Run(() => DockerInfo.ParseInspect(r.Out));
    }

    public async Task<List<StatRow>> Stats(IEnumerable<string> containers)
    {
        var r = await ssh.Run("docker stats --no-stream --format '" + DockerInfo.StatsFormat + "' " + string.Join(" ", containers.Select(Safe)), 40);
        if (!r.Ok)
            throw new Exception(r.Message);
        return DockerInfo.ParseStats(r.Out);
    }

    public void OpenShell(string container) => ssh.OpenTerminal("docker exec -it " + Safe(container) + " sh -c 'command -v bash >/dev/null && exec bash || exec sh'");

    // ---------- konsol ----------

    public static readonly ConsoleCommand Prune =
        new ConsoleCommand("docker image prune && docker builder prune", "docker image prune -f && docker builder prune -f", false);
    public static readonly ConsoleCommand DiskUsage = new ConsoleCommand("df -h && docker system df", "df -h -x tmpfs -x overlay; echo; docker system df", false);

    static string Safe(string container)
    {
        if (!Shell.SafeName(container))
            throw new ArgumentException(T.UnsafeContainer(container));
        return container;
    }
}
