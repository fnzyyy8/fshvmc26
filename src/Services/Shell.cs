using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>Menyusun perintah shell Linux dengan aman.</summary>
public static class Shell
{
    public static string Quote(string s) { return "'" + s.Replace("'", "'\\''") + "'"; }

    /// <summary>Nama container atau layanan yang aman dipakai tanpa tanda kutip.</summary>
    public static bool SafeName(string n) { return Regex.IsMatch(n ?? "", @"^[A-Za-z0-9][A-Za-z0-9_.@:\\-]*\z"); }
}
