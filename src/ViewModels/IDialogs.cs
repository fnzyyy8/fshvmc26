using System.Threading.Tasks;

namespace VmControl;

/// <summary>Hal yang butuh jendela. Dipisah supaya ViewModel bisa diuji tanpa tampilan.</summary>
public interface IDialogs
{
    /// <param name="yes">Tulisan tombolnya: kata kerja tindakannya.</param>
    /// <param name="no">Kosong berarti Batal. Enter, Esc, dan X selalu berarti ini.</param>
    /// <param name="danger">Bisa menghilangkan data.</param>
    bool Ask(string question, string yes, string no = null, bool danger = false);
    /// <param name="good">Kabar baik, bukan peringatan.</param>
    void Notify(string message, bool good = false);
    /// <summary>null jika dibatalkan.</summary>
    string PickFolder(string start);
    /// <summary>Tempat menyimpan file zip. null jika dibatalkan.</summary>
    string PickSaveFile(string name);
    /// <summary>Nomor pilihan yang dicentang, atau null jika dibatalkan.</summary>
    int[] PickMany(string title, string[] items);
    bool EditProject(ProjectEditViewModel project);
    /// <summary>false jika dibatalkan.</summary>
    Task<bool> Connect(ConnectViewModel connect);
    /// <summary>false jika clipboard sedang dipakai program lain.</summary>
    bool Copy(string text);
}
