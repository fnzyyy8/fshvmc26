using System;
using System.Linq;

namespace VmControl;

/// <summary>Dijalankan saat aplikasi dicopot. Setelan, VM, dan proyek tidak disentuh di sini; lihat Farewell.</summary>
public class Removal
{
    readonly CliInstaller cli;
    readonly Autostart autostart;

    public Removal(CliInstaller cli, Autostart autostart)
    {
        this.cli = cli;
        this.autostart = autostart;
    }

    /// <summary>Hanya melepas yang memakai program ini. Salinan VM Control lain di laptop yang sama tidak terganggu.</summary>
    public void Detach(string exe)
    {
        if (Same(cli.Owner, exe))
            cli.Enabled = false;
        if (Same(autostart.Target, exe))
            autostart.Enabled = false;
        cli.Announced.Wait(TimeSpan.FromSeconds(10)); // programnya ditutup setelah ini
    }

    /// <summary>Data di laptop ini hanya dipakai program ini. Salinan lain, misalnya hasil build, memakai setelan dan VM yang sama.</summary>
    public bool OwnsData(string exe) => new[] { cli.Owner, autostart.Target }.All(x => x == null || Same(x, exe));

    static bool Same(string a, string b) => a != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
