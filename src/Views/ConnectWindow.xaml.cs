using System.IO;
using System.Linq;
using System.Windows;

namespace VmControl;

public partial class ConnectWindow : Wpf.Ui.Controls.FluentWindow
{
    public ConnectWindow(ConnectViewModel connect)
    {
        InitializeComponent();
        DataContext = connect;
        MaxHeight = SystemParameters.WorkArea.Height;
        connect.Done += () => DialogResult = true;
        Closed += (_, _) => connect.Stop();
        DragOver += AcceptFolder;
        Drop += (_, e) =>
        {
            if (DroppedFolder(e) is string dir)
                _ = connect.Choose(dir);
        };
    }

    /// <summary>Folder yang sedang diseret dari File Explorer, atau null.</summary>
    public static string DroppedFolder(DragEventArgs e) => (e.Data.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault(Directory.Exists);

    public static void AcceptFolder(object sender, DragEventArgs e)
    {
        e.Effects = DroppedFolder(e) == null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }
}
