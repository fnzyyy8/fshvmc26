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

    public bool Ask(string question)
    {
        return MessageBox.Show(Owner, question, "VM Control", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    public void Notify(string message) { OnNotify?.Invoke(message); }

    public string PickFolder(string start)
    {
        using (var f = new WF.FolderBrowserDialog { SelectedPath = start ?? "", Description = "Pilih folder proyek" })
            return f.ShowDialog() == WF.DialogResult.OK ? f.SelectedPath : null;
    }

    public bool EditProject(ProjectEditViewModel project)
    {
        return new ProjectWindow(project) { Owner = Owner, Icon = Owner.Icon }.ShowDialog() == true;
    }

    public bool Copy(string text)
    {
        try { Clipboard.SetDataObject(text, true); return true; }
        catch (COMException) { return false; }
    }
}
