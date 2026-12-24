namespace VmControl;

/// <summary>Perintah yang keluarannya ditampilkan di halaman Konsol. Title adalah versi ringkas untuk dibaca.</summary>
public record ConsoleCommand(string Title, string Script, bool Root)
{
    public static ConsoleCommand In(string dir, string command, bool root)
    {
        return new ConsoleCommand(command, "cd " + Shell.Quote(dir) + "\n" + command, root);
    }
}
