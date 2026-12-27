using System;
using System.Linq;
using System.Reflection;

namespace VmControl;

/// <summary>Versi aplikasi dan halaman tempat installer barunya. Keduanya diisi di VmControl.csproj.</summary>
public static class AppRelease
{
    static readonly Assembly App = typeof(AppRelease).Assembly;

    public static string Version => App.GetName().Version.ToString(3);

    /// <summary>null selama halaman rilisnya belum ada.</summary>
    public static string PageUrl => Page(App.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "ReleasesUrl")?.Value);

    /// <summary>Hanya https: alamat lain bisa menjalankan program atau dibelokkan.</summary>
    public static string Page(string url) => Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u.AbsoluteUri : null;
}
