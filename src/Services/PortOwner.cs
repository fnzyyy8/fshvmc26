using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Windows.Win32;
using Windows.Win32.NetworkManagement.IpHelper;

namespace VmControl;

/// <summary>Mencari program Windows yang memegang sebuah port.</summary>
public static class PortOwner
{
    const uint IPv4 = 2, IPv6 = 23;

    /// <summary>Nama program yang menerima koneksi di port ini, atau null.</summary>
    public static string Find(int port)
    {
        // Letak kolom sesuai MIB_TCPROW_OWNER_PID dan MIB_TCP6ROW_OWNER_PID.
        var pid = Rows(IPv4, 24, 8, 20).Concat(Rows(IPv6, 56, 20, 52)).Where(r => r.Port == port).Select(r => (int?)r.Pid).FirstOrDefault();
        if (pid == null)
            return null;
        try
        {
            using (var p = Process.GetProcessById(pid.Value))
                return p.ProcessName;
        }
        catch (ArgumentException) { return null; } // baru saja berhenti
        catch (InvalidOperationException) { return null; }
    }

    static List<(int Port, int Pid)> Rows(uint family, int size, int portAt, int pidAt)
    {
        uint length = 0;
        PInvoke.GetExtendedTcpTable(default, ref length, false, family, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_LISTENER, 0);
        for (int i = 0; i < 5; i++)
        {
            var table = new byte[length + 1024]; // tabelnya bisa bertambah di antara dua panggilan
            length = (uint)table.Length;
            if (PInvoke.GetExtendedTcpTable(table, ref length, false, family, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_LISTENER, 0) != 0)
                continue;
            return Enumerable.Range(0, BitConverter.ToInt32(table, 0)).Select(n => 4 + n * size)
                .Select(at => (table[at + portAt] << 8 | table[at + portAt + 1], BitConverter.ToInt32(table, at + pidAt))).ToList();
        }
        return new List<(int, int)>();
    }
}
