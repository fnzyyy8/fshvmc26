namespace VmControl;

public enum MainAction { None, Run, Open, TurnOnAndRun }

/// <summary>Tombol proyek yang tampil. Yang tidak ada gunanya pada keadaan ini tidak ditampilkan.</summary>
/// <param name="Open">Tombol Buka kedua, di samping Jalankan.</param>
public record ProjectButtons(MainAction Main, bool Open, bool Stop, bool Restart)
{
    /// <param name="total">Jumlah container proyek ini.</param>
    /// <param name="links">Jumlah alamat yang bisa dibuka di browser.</param>
    public static ProjectButtons For(bool dockerOn, int total, int running, int links)
    {
        if (!dockerOn)
            return new ProjectButtons(MainAction.TurnOnAndRun, false, false, false);
        // Aplikasinya berjalan langsung di VM, tanpa container.
        if (running == 0 && links > 0)
            return new ProjectButtons(total == 0 ? MainAction.Open : MainAction.Run, total > 0, false, false);
        if (running == 0)
            return new ProjectButtons(MainAction.Run, false, false, false);
        if (running < total)
            return new ProjectButtons(MainAction.Run, links > 0, true, true);
        return new ProjectButtons(links > 0 ? MainAction.Open : MainAction.None, false, true, true);
    }
}
