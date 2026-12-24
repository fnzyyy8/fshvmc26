using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

public enum UnitCommand { Start, Stop, Restart }

/// <summary>Layanan systemd, log, dan paket Ubuntu di VM.</summary>
public class SystemService
{
    readonly SshClient ssh;
    public SystemService(SshClient ssh) { this.ssh = ssh; }

    public static readonly ConsoleCommand Upgrade = new ConsoleCommand("apt update && apt upgrade",
        "export DEBIAN_FRONTEND=noninteractive; apt-get update && apt-get -y -o Dpkg::Options::=--force-confold upgrade", true);

    public async Task<List<ServiceRow>> List() => Parse((await ssh.Run("systemctl list-units --type=service --all --no-legend --plain --no-pager", 40)).Out);

    public static List<ServiceRow> Parse(string text)
    {
        return text.Split('\n').Select(l => Regex.Match(l, @"^(\S+)\s+(\S+)\s+(\S+)\s+(\S+)\s+(.*)$"))
            .Where(m => m.Success && m.Groups[2].Value != "not-found")
            .Select(m => new ServiceRow
            {
                Name = m.Groups[1].Value.Replace(".service", ""),
                State = m.Groups[3].Value + " (" + m.Groups[4].Value + ")",
                Desc = m.Groups[5].Value
            }).ToList();
    }

    /// <summary>Aplikasi ini terhubung lewat layanan tersebut, jadi tidak boleh dihentikan dari sini.</summary>
    public static bool ControlsVm(string service) => Regex.IsMatch(service, @"^(ssh|systemd-networkd|NetworkManager)\z");

    public static string Script(UnitCommand command, string service) => "systemctl " + command.ToString().ToLowerInvariant() + " " + Unit(service);

    public Task Run(UnitCommand command, string service, Action<string> onLine, CancellationToken ct)
    {
        if (command == UnitCommand.Stop && ControlsVm(service))
            throw new InvalidOperationException(service + " dipakai untuk mengendalikan VM.");
        return ssh.Stream(Script(command, service), true, 120, onLine, ct);
    }

    public static ConsoleCommand ServiceLog(string service) =>
        new ConsoleCommand("journalctl -u " + service, "journalctl -u " + Unit(service) + " -n 200 --no-pager", true);

    public async Task<string> Journal()
    {
        var r = await ssh.Run("journalctl -n 300 --no-pager", 40, true);
        return Regex.Replace(r.Out + r.Err, @"\x1b\[[0-9;?]*[a-zA-Z]", "");
    }

    static string Unit(string service)
    {
        if (!Shell.SafeName(service))
            throw new ArgumentException("Nama layanan tidak aman: " + service);
        return Shell.Quote(service + ".service");
    }
}
