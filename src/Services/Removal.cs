using System;

namespace VmControl;

/// <summary>Dijalankan saat aplikasi dicopot. Setelan, VM, dan proyek dibiarkan, supaya masih ada setelah dipasang lagi.</summary>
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

    static bool Same(string a, string b) => a != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
