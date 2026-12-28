using System;
using System.IO;
using System.Linq;

namespace VmControl;

/// <summary>Proyek yang dikenali dari satu folder, belum disimpan.</summary>
/// <param name="Look">null jika tidak ada file compose.</param>
public record NewProject(ProjectConfig Project, bool IsNew, ComposeLook Look, bool Known = false)
{
    /// <summary>Aturannya sama dengan mengetik docker di folder itu. Melempar InvalidOperationException dengan pesan untuk pengguna.</summary>
    public static NewProject From(AppConfig config, string dir, Func<string, bool> taken = null)
    {
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && ProjectFinder.TooBroad(dir))
            throw new InvalidOperationException(T.PickedTooBroad(dir));
        var match = ProjectFinder.Find(config, dir, taken);
        var p = match.Project;
        if (!match.IsNew)
            return new NewProject(p, false, null);
        var look = ComposeLook.At(p.WindowsDir);
        // Repositori yang menyimpan file compose di subfolder: yang dipilih pengguna yang dipakai.
        if (look == null && !match.Known && match.VmPath != p.VmDir && (look = ComposeLook.At(dir)) != null)
            p.ComposeFiles = string.Join(", ", look.Files.Select(f => ProjectFinder.ToVm(p, f).Substring(p.VmDir.Length + 1)));
        return new NewProject(p, true, look, match.Known);
    }
}
