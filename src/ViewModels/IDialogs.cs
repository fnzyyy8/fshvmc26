namespace VmControl;

/// <summary>Hal yang butuh jendela. Dipisah supaya ViewModel bisa diuji tanpa tampilan.</summary>
public interface IDialogs
{
    bool Ask(string question);
    /// <param name="good">Kabar baik, bukan peringatan.</param>
    void Notify(string message, bool good = false);
    /// <summary>null jika dibatalkan.</summary>
    string PickFolder(string start);
    /// <summary>Nomor pilihan yang dicentang, atau null jika dibatalkan.</summary>
    int[] PickMany(string title, string[] items);
    bool EditProject(ProjectEditViewModel project);
    /// <summary>false jika clipboard sedang dipakai program lain.</summary>
    bool Copy(string text);
}
