using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace VmControl;

/// <summary>
/// Memberi tahu file yang berubah di VM. Memakai inotify langsung dari perl, yang selalu ada di Ubuntu,
/// jadi tidak ada yang perlu dipasang di VM. Prosesnya berhenti sendiri saat koneksinya ditutup.
/// </summary>
public class VmWatcher : IDisposable
{
    /// <summary>
    /// Argumen: folder proyek, lalu yang dilewati ("nama" atau "/path"). Baris keluaran: "+" dan path dalam hex, "SIAP", atau "PENUH".
    /// Nomor syscall 294, 254, dan 255 (inotify_init1, inotify_add_watch, inotify_rm_watch) berlaku untuk x86_64.
    /// </summary>
    public const string Script = """
        use strict; $| = 1;
        my ($root, @skip) = @ARGV;
        chdir $root or exit 3;
        my %beside; for (@skip) { push @{$beside{$1}}, $2 if m{^([^/@]+)@([^/]+)$} }
        my %name = map { $_ => 1 } grep { !m{^/} } @skip;
        my %path = map { substr($_, 1) => 1 } grep { m{^/} } @skip;
        my $fd = syscall(294, 0); exit 4 if $fd < 0;
        open(my $in, "<&=", $fd) or exit 4;
        my (%dir, %seen);
        my $mask = 0x2 | 0x4 | 0x8 | 0x40 | 0x80 | 0x100 | 0x200 | 0x400 | 0x800 | 0x01000000 | 0x02000000;
        my $full = sub { print "PENUH\n"; exit 5 };
        my $skipped = sub { my ($f) = @_; my ($d, $n) = $f =~ m{^(.*?)([^/]*)$}s; $name{$n} || $path{$f} || $beside{$n} && grep { -f "./$d$_" } @{$beside{$n}} };
        my $add; $add = sub {
            my @todo = ($_[0]);
            while (@todo) {
                my $d = shift @todo;
                my $where = $d eq "" ? "." : "./$d";
                my $wd = syscall(254, $fd, $where, $mask);
                if ($wd < 0) { $full->() if $! == 28 || $! == 12; next }
                $dir{$wd} = $d;
                opendir(my $h, $where) or next;
                for (readdir $h) {
                    next if $_ eq "." || $_ eq "..";
                    my $f = $d eq "" ? $_ : "$d/$_";
                    push @todo, $f if !$skipped->($f) && lstat("./$f") && -d _;
                }
            }
        };
        $add->("");
        print "SIAP\n";
        my $since = 0;
        while (sysread($in, my $buf, 65536)) {
            while (length $buf) {
                my ($wd, $m, $cookie, $len) = unpack("iIII", $buf);
                my $n = substr($buf, 16, $len); $n =~ s/\0.*//s;
                $buf = substr($buf, 16 + $len);
                $full->() if $m & 0x4000;
                if ($m & 0x8000) { delete $dir{$wd}; next }
                my $d = $dir{$wd}; next if !defined $d;
                if ($d eq "" && $m & 0xC00) { $full->() }
                next if $n eq "";
                my $f = $d eq "" ? $n : "$d/$n";
                next if $skipped->($f);
                if ($m & 0x40000000) {
                    next if !($m & 0x3C0);
                    if ($m & 0x40) {
                        for my $w (keys %dir) { if ($dir{$w} eq $f || index($dir{$w}, "$f/") == 0) { syscall(255, $fd, $w + 0); delete $dir{$w} } }
                    }
                    $add->($f) if $m & 0x180;
                }
                $seen{$f} = 1;
            }
            my $r = ""; vec($r, $fd, 1) = 1;
            $since ||= time; # file yang ditulis terus-menerus tidak boleh menahan laporan
            next if keys %seen < 500 && time - $since < 2 && select($r, undef, undef, 0.3);
            print "+", unpack("H*", $_), "\n" for keys %seen;
            %seen = (); $since = 0;
        }
        """;

    readonly LogStream stream;
    volatile bool ready, full;

    /// <summary>Pemantauan sudah lengkap, sehingga perubahan sesudahnya pasti dilaporkan.</summary>
    public bool Ready => ready && !Ended;
    public bool Ended => full || stream.Ended;
    public DateTime Started { get; } = DateTime.UtcNow;

    /// <param name="changed">Dipanggil dari thread lain.</param>
    public VmWatcher(SshClient ssh, string vmDir, IEnumerable<string> prune, Action<string> changed, Action onReady)
    {
        var command = "perl -e " + Shell.Quote(Script) + " -- " + Shell.Quote(vmDir) + " " + string.Join(" ", prune.Select(x => Shell.Quote(x.TrimEnd('/'))));
        stream = new LogStream(ssh, command, line =>
        {
            if (line == "SIAP")
            {
                ready = true;
                onReady();
            }
            else if (line == "PENUH")
                full = true;
            else if (Decode(line) is string path)
                changed(path);
        });
    }

    /// <summary>null jika bukan baris perubahan, misalnya pesan dari ssh.</summary>
    public static string Decode(string line)
    {
        if (line.Length < 3 || line[0] != '+' || line.Length % 2 == 0 || !line.Skip(1).All(char.IsAsciiHexDigit))
            return null;
        return Encoding.UTF8.GetString(Convert.FromHexString(line.AsSpan(1)));
    }

    public void Dispose() => stream.Dispose();
}
