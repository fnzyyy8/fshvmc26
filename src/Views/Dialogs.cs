using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using WF = System.Windows.Forms;

namespace VmControl;

public class Dialogs : IDialogs
{
    /// <summary>Diisi setelah jendela utama dibuat.</summary>
    public Window Owner;
    public Action<string, bool> OnNotify;

    public bool Ask(string question, string yes, string no = null, bool danger = false) => new AskWindow(question, yes, no, danger).ShowOver(Owner);

    public void Notify(string message, bool good = false) => OnNotify?.Invoke(message, good);

    public string PickFolder(string start)
    {
        using (var f = new WF.FolderBrowserDialog { SelectedPath = start ?? "", Description = T.PickProjectFolder })
            return f.ShowDialog() == WF.DialogResult.OK ? f.SelectedPath : null;
    }

    public string PickSaveFile(string name)
    {
        using (var f = new WF.SaveFileDialog { FileName = name, DefaultExt = "zip", Filter = "ZIP|*.zip", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop) })
            return f.ShowDialog() == WF.DialogResult.OK ? f.FileName : null;
    }

    public bool EditProject(ProjectEditViewModel project) => new ProjectWindow(project) { Owner = Owner, Icon = Owner.Icon }.ShowDialog() == true;

    public Task<bool> Connect(ConnectViewModel connect) => Task.FromResult(new ConnectWindow(connect) { Owner = Owner, Icon = Owner.Icon }.ShowDialog() == true);

    public int[] PickMany(string title, string[] items)
    {
        var w = new PickWindow(title, items);
        return w.ShowOver(Owner) ? w.Chosen : null;
    }

    public bool Copy(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, true);
            return true;
        }
        catch (COMException) { return false; }
    }
}
