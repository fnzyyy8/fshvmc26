using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using VmControl;

/// <summary>Port container: membaca, membuka, dan menjelaskan bentrok.</summary>
static partial class Tests
{
    static void PortParsing()
    {
        Func<string, string> parse = s => string.Join(" ", DockerPorts.Parse(s).Select(p => p.Host + ":" + p.Port + ">" + p.Inner));
        Ok(parse("0.0.0.0:8000->80/tcp, [::]:8000->80/tcp") == "127.0.0.1:8000>80", "port IPv4 dan IPv6 dihitung satu kali");
        Ok(parse("0.0.0.0:8000->80/tcp, :::8000->80/tcp") == "127.0.0.1:8000>80" && parse("[::]:8000->80/tcp") == "::1:8000>80", "format IPv6 lama, dan port khusus IPv6");
        Ok(parse("127.0.0.1:5432->5432/tcp") == "127.0.0.1:5432>5432", "port khusus loopback");
        Ok(parse("0.0.0.0:3000-3002->3100-3102/tcp") == "127.0.0.1:3000>3100 127.0.0.1:3001>3101 127.0.0.1:3002>3102", "rentang port");
        Ok(parse("80/tcp") == "" && parse("") == "" && parse(null) == "", "port yang tidak dipublikasikan diabaikan");
        Ok(parse("0.0.0.0:53->53/udp") == "" && parse("0.0.0.0:53->53/udp, 0.0.0.0:53->53/tcp") == "127.0.0.1:53>53", "UDP diabaikan");
        Ok(parse("10.0.2.15:81->80/tcp") == "10.0.2.15:81>80", "alamat VM tertentu dipertahankan");
        var a = C("a", "running", "Up");
        a.Ports = "0.0.0.0:8001->80/tcp";
        var b = C("b", "exited", "Exited (0)");
        b.Ports = "0.0.0.0:8002->80/tcp";
        Ok(DockerPorts.Of(new[] { a, b }).Single().Port == 8001, "hanya container yang berjalan");
    }
}
