using System.Windows;

namespace VmControl;

public partial class ProjectWindow : Wpf.Ui.Controls.FluentWindow
{
    public ProjectWindow(ProjectEditViewModel project)
    {
        InitializeComponent();
        DataContext = project;
        MaxHeight = SystemParameters.WorkArea.Height;
        project.Saved += () => DialogResult = true;
    }
}
