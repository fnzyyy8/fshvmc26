using System;
using System.Windows;

namespace VmControl;

public partial class ProjectWindow : Wpf.Ui.Controls.FluentWindow
{
    public ProjectWindow(ProjectEditViewModel project)
    {
        InitializeComponent();
        DataContext = project;
        MaxHeight = SystemParameters.WorkArea.Height;
        // Saat Pengaturan lain dibuka, jendelanya memanjang ke bawah. Tombol Simpan tidak boleh keluar layar.
        SizeChanged += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            if (IsLoaded && Top + ActualHeight > area.Bottom)
                Top = Math.Max(area.Top, area.Bottom - ActualHeight);
        };
        project.Saved += () => DialogResult = true;
    }
}
