using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VmControl;

/// <param name="Host">Alamat di VM tempat port ini bisa dihubungi.</param>
/// <param name="Inner">Port di dalam container.</param>
public record PublishedPort(string Host, int Port, int Inner);

/// <summary>Membaca kolom Ports dari "docker ps".</summary>
public static class DockerPorts
{
    /// <summary>Hanya TCP yang dipublikasikan, satu kali untuk tiap port.</summary>
    public static List<PublishedPort> Parse(string ports)
    {
        var all = new List<PublishedPort>();
        foreach (var item in (ports ?? "").Split(',', StringSplitOptions.TrimEntries))
        {
            var m = Regex.Match(item, @"^(.*):(\d+)(?:-(\d+))?->(\d+)(?:-\d+)?/tcp\z");
            if (!m.Success)
                continue;
            int first = int.Parse(m.Groups[2].Value), last = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : first, inner = int.Parse(m.Groups[4].Value);
            for (int p = first; p <= last && p < 65536; p++)
                all.Add(new PublishedPort(HostOf(m.Groups[1].Value), p, inner + p - first));
        }
        return Distinct(all);
    }

    public static List<PublishedPort> Of(IEnumerable<ContainerInfo> containers) =>
        Distinct(containers.Where(c => c.Running).SelectMany(c => Parse(c.Ports)));

    static List<PublishedPort> Distinct(IEnumerable<PublishedPort> ports) =>
        ports.GroupBy(p => p.Port).Select(g => g.OrderBy(p => p.Host != "127.0.0.1").First()).OrderBy(p => p.Port).ToList();

    static string HostOf(string bound)
    {
        var host = bound.Trim('[', ']');
        return host == "0.0.0.0" || host == "" ? "127.0.0.1" : host == "::" ? "::1" : host;
    }
}
