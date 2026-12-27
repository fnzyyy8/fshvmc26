using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Ui = Wpf.Ui.Controls;

namespace VmControl;

/// <summary>Jendela kecil dengan isi di tengah dan tombol di kanan bawah.</summary>
public class DialogWindow : Ui.FluentWindow
{
    readonly StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 16, 24, 20) };
    readonly DockPanel root = new DockPanel();

    public DialogWindow(double width)
    {
        Title = "VM Control";
        Width = width;
        MinHeight = 0;
        MaxHeight = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ExtendsContentIntoTitleBar = true;
        var bar = new Ui.TitleBar { Title = Title, ShowMaximize = false, ShowMinimize = false };
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(buttons);
        Content = root;
    }

    protected void Body(UIElement body) => root.Children.Add(body);

    /// <param name="result">true: dialog disetujui.</param>
    protected Ui.Button AddButton(string text, bool result, Ui.ControlAppearance look, bool isDefault)
    {
        var b = new Ui.Button { Content = text, Appearance = look, IsDefault = isDefault, IsCancel = !result, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
        if (result)
            b.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(b);
        return b;
    }

    /// <summary>Jendela utama yang belum pernah tampil tidak bisa menjadi pemilik dialog.</summary>
    public bool ShowOver(Window owner)
    {
        bool shown = owner != null && new WindowInteropHelper(owner).Handle != 0;
        if (shown)
        {
            Owner = owner;
            Icon = owner.Icon;
        }
        // Tanpa jendela utama, misalnya setelah dicopot: jangan tersembunyi di belakang Setelan Windows.
        if (owner == null)
            ShowInTaskbar = Topmost = true;
        WindowStartupLocation = shown && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        return ShowDialog() == true;
    }
}

/// <summary>Pertanyaan dengan dua tombol. Enter, Esc, dan X berarti tidak.</summary>
public class AskWindow : DialogWindow
{
    public string Question { get; }

    public AskWindow(string question, string yes, string no, bool danger) : base(480)
    {
        Question = question;
        var text = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 12, 24, 0) };
        Body(new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var act = AddButton(yes, true, Ui.ControlAppearance.Secondary, false);
        if (danger)
            act.SetResourceReference(ForegroundProperty, "SystemFillColorCriticalBrush");
        var safe = AddButton(no ?? T.Cancel, false, Ui.ControlAppearance.Primary, true);
        Loaded += (_, _) => safe.Focus();
    }
}
