using System;
using System.Windows;

namespace VmControl;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    /// <summary>Jendela disembunyikan lewat tombol X; aplikasinya tetap berjalan.</summary>
    public event Action HiddenByUser;

    public MainWindow(MainViewModel main)
    {
        InitializeComponent();
        DataContext = main;
        Look.FollowWindows(this);
        IsVisibleChanged += (s, e) => main.App.WindowVisible = IsVisible;
        AllowDrop = true;
        DragOver += ConnectWindow.AcceptFolder;
        Drop += (s, e) =>
        {
            if (main.NormalMode && ConnectWindow.DroppedFolder(e) is string dir)
                Dispatcher.BeginInvoke(() => // File Explorer menunggu sampai Drop selesai
                {
                    main.SelectedPage = Page.Projects;
                    _ = main.Projects.AddFrom(dir);
                });
        };
        Closing += (s, e) =>
        {
            if (main.App.Quitting)
                return;
            e.Cancel = true;
            Hide();
            HiddenByUser?.Invoke();
        };
    }

    public void Open()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }
}
