using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VmControl;

/// <summary>Penulis tar minimal. tar.exe bawaan Windows salah membaca daftar file dengan nama Unicode.</summary>
public class TarWriter
{
    readonly Stream o;
    readonly byte[] buf = new byte[131072];
    public TarWriter(Stream output) { o = output; }
    /// <summary>Skrip yang baris pertamanya berakhiran CRLF. Linux gagal menjalankannya.</summary>
    public List<string> CrlfScripts { get; } = new List<string>();
    /// <summary>Ukuran dan waktu file di Windows saat dikirim.</summary>
    public Dictionary<string, FileEntry> Sent { get; } = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
    /// <summary>Folder di dalam tar.</summary>
    public string Prefix = "";
    /// <summary>File bisa diubah semua pengguna di VM, supaya container tanpa root juga bisa menulisnya.</summary>
    public bool Open;

    /// <summary>false jika file hilang atau terkunci saat dibaca.</summary>
    public bool Add(string rel, string path)
    {
        FileStream f;
        try
        {
            f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        using (f)
        {
            long size = f.Length;
            var modified = VmReader.Unix(File.GetLastWriteTimeUtc(path)); // sebelum isinya dibaca: perubahan sesudahnya akan terlihat sebagai perubahan baru
            long mtime = (long)modified;
            int n = f.Read(buf, 0, buf.Length);
            bool exec = n > 1 && buf[0] == '#' && buf[1] == '!';
            int eol = exec ? Array.IndexOf(buf, (byte)'\n', 0, n) : -1;
            if (eol > 0 && buf[eol - 1] == '\r')
                CrlfScripts.Add(rel);
            Sent[rel] = new FileEntry { Size = size, Mtime = modified };
            var full = Prefix + rel;
            var name = Encoding.UTF8.GetBytes(full);
            // Dengan detik bulat, dua file berukuran sama dari detik yang sama tidak bisa dibedakan setelah "mv" di VM.
            if (Open || name.Length > 99 || name.Length != full.Length || size >= 8L << 30)
            {
                var pax = Concat(Record("path", full), Record("size", size.ToString()));
                if (Open)
                    pax = Concat(pax, Record("mtime", modified.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)));
                Header(Encoding.ASCII.GetBytes("pax"), pax.Length, mtime, 'x', false);
                o.Write(pax, 0, pax.Length);
                Pad(pax.Length);
                name = Encoding.ASCII.GetBytes("file");
            }
            Header(name, size >= 8L << 30 ? 0 : size, mtime, '0', exec);
            // Tulis tepat sebanyak "size" walau file berubah saat dibaca.
            long left = size;
            while (left > 0)
            {
                if (n <= 0)
                {
                    Array.Clear(buf, 0, buf.Length);
                    n = buf.Length;
                }
                int w = (int)Math.Min(n, left);
                o.Write(buf, 0, w);
                left -= w;
                n = left > 0 ? f.Read(buf, 0, buf.Length) : 0;
            }
            Pad(size);
            return true;
        }
    }

    public void Add(string name, byte[] content)
    {
        Header(Encoding.ASCII.GetBytes(name), content.Length, 0, '0', false);
        o.Write(content, 0, content.Length);
        Pad(content.Length);
    }

    public void Finish()
    {
        o.Write(new byte[1024], 0, 1024);
        o.Flush();
    }

    void Pad(long size)
    {
        int p = (int)((512 - size % 512) % 512);
        o.Write(new byte[512], 0, p);
    }

    static byte[] Concat(byte[] a, byte[] b)
    {
        var r = new byte[a.Length + b.Length];
        a.CopyTo(r, 0);
        b.CopyTo(r, a.Length);
        return r;
    }

    static byte[] Record(string key, string value)
    {
        int body = Encoding.UTF8.GetByteCount(" " + key + "=" + value + "\n");
        int len = body + 1;
        while (body + len.ToString().Length != len)
            len = body + len.ToString().Length;
        return Encoding.UTF8.GetBytes(len + " " + key + "=" + value + "\n");
    }

    void Header(byte[] name, long size, long mtime, char type, bool exec)
    {
        var h = new byte[512];
        name.CopyTo(h, 0);
        Put(h, 100, exec ? Open ? "0000777" : "0000755" : Open ? "0000666" : "0000644");
        Put(h, 108, "0000000");
        Put(h, 116, "0000000");
        Put(h, 124, Convert.ToString(size, 8).PadLeft(11, '0'));
        Put(h, 136, Convert.ToString(Math.Max(0, mtime), 8).PadLeft(11, '0'));
        Put(h, 148, "        ");
        h[156] = (byte)type;
        Put(h, 257, "ustar");
        Put(h, 263, "00");
        int sum = 0;
        foreach (var b in h)
            sum += b;
        Put(h, 148, Convert.ToString(sum, 8).PadLeft(6, '0'));
        h[154] = 0;
        h[155] = (byte)' ';
        o.Write(h, 0, 512);
    }
    static void Put(byte[] h, int at, string s) => Encoding.ASCII.GetBytes(s).CopyTo(h, at);
}
