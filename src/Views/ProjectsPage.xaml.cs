using System.Windows.Controls;
using System.Windows.Input;

namespace VmControl;

public partial class ProjectsPage : UserControl
{
    public ProjectsPage() { InitializeComponent(); }

    /// <summary>Panah kanan membuka grup, panah kiri melipatnya.</summary>
    void OnNavKey(object sender, KeyEventArgs e)
    {
        var row = Nav.SelectedItem as NavRow;
        if (row == null || row.Expanded == null || e.Key != Key.Left && e.Key != Key.Right)
            return;
        if (row.Expanded != (e.Key == Key.Right))
            ((ProjectsViewModel)DataContext).ToggleCommand.Execute(row);
        e.Handled = true;
    }
}
