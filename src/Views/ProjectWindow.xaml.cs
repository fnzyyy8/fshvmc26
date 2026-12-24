using System.Windows;

namespace VmControl;

public partial class ProjectWindow : Window
{
    public ProjectWindow(ProjectEditViewModel project)
    {
        InitializeComponent();
        DataContext = project;
        project.Saved += () => DialogResult = true;
    }
}
