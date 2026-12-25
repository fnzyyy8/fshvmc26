using System;
using System.Runtime.InteropServices;
using System.Windows;
using WF = System.Windows.Forms;

namespace VmControl;

public class Dialogs : IDialogs
{
    /// <summary>Diisi setelah jendela utama dibuat.</summary>
    public Window Owner;
    public Action<string> OnNotify;

    public bool Ask(string question) =>
        MessageBox.Show(Owner, question, "VM Control", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public void Notify(string message) => OnNotify?.Invoke(message);

    public string PickFolder(string start)
    {
        using (var f = new WF.FolderBrowserDialog { SelectedPath = start ?? "", Description = "Pilih folder proyek" })
            return f.ShowDialog() == WF.DialogResult.OK ? f.SelectedPath : null;
    }

    public bool EditProject(ProjectEditViewModel project) => new ProjectWindow(project) { Owner = Owner, Icon = Owner.Icon }.ShowDialog() == true;

    public int[] PickMany(string title, string[] items)
    {
        var w = new PickWindow(title, items) { Owner = Owner, Icon = Owner.Icon };
        return w.ShowDialog() == true ? w.Chosen : null;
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
