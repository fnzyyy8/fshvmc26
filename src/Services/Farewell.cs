using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Bertanya setelah aplikasi dicopot: simpan atau hapus datanya. Installer hanya memberi 30 detik dan menghapus folder aplikasi,
/// jadi pertanyaannya ditampilkan oleh salinan program di folder sementara.
/// </summary>
public class Farewell
{
    public const string Argument = "--setelah-dicopot";
    const string Prefix = "VMControl-copot-";
    readonly LeftoverData data;
    readonly IDialogs dialogs;

    // Diganti oleh tes.
    internal Func<Task<bool>> TurnOff;
    internal Func<Task> ForceOff;

    public Farewell(AppConfig config, IDialogs dialogs)
    {
        this.dialogs = dialogs;
        data = new LeftoverData(config);
        var qemu = new QemuService(config, new SshClient(config));
        TurnOff = () => qemu.Stop(_ => { });
        ForceOff = qemu.ForceStop;
    }

    /// <summary>Tidak ada yang dihapus tanpa dua kali persetujuan. Menutup pertanyaannya berarti menyimpan data.</summary>
    public async Task Run()
    {
        if (data.Existing().Count == 0)
            return;
        var size = (data.Bytes() / (double)(1 << 30)).ToString("0.0", Lang.Culture);
        if (!dialogs.Ask(T.AskDeleteData(size), T.DeleteAllData, T.KeepData, true) || !dialogs.Ask(T.AskDeleteForever(size), T.DeleteForever, T.KeepData, true))
        {
            if (!await TurnOff())
                dialogs.Notify(T.DataKeptStillOn);
            return;
        }
        await ForceOff(); // disknya akan dihapus, jadi tidak perlu menunggu VM mati dengan rapi
        var left = await Task.Run(() => data.Delete());
        dialogs.Notify(left.Count == 0 ? T.DataDeleted : T.DataLeft(string.Join("\n", left)), left.Count == 0);
    }

    /// <summary>Dipanggil saat pencopotan, sebelum folder aplikasi dihapus.</summary>
    public static void Launch(string exe, string configPath)
    {
        var dir = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "VMControl.exe");
        File.Copy(exe, copy);
        Process.Start(new ProcessStartInfo(copy, Argument + " --config \"" + configPath + "\"") { UseShellExecute = true, WorkingDirectory = dir });
    }

    /// <summary>Program yang berjalan tidak bisa menghapus dirinya sendiri.</summary>
    public static void RemoveCopy(string exe)
    {
        var dir = Path.GetDirectoryName(exe);
        if (!Path.GetFileName(dir).StartsWith(Prefix, StringComparison.Ordinal))
            return;
        Process.Start(new ProcessStartInfo("cmd.exe", "/d /c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + dir + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
    }
}
