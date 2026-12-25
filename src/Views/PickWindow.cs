using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace VmControl;

/// <summary>Daftar centang sederhana.</summary>
public class PickWindow : Window
{
    readonly CheckBox[] boxes;
    public int[] Chosen => Enumerable.Range(0, boxes.Length).Where(i => boxes[i].IsChecked == true).ToArray();

    public PickWindow(string title, string[] items)
    {
        Title = "VM Control";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 600;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        boxes = items.Select(i => new CheckBox { Content = new TextBlock { Text = i } }).ToArray();
        var list = new StackPanel();
        foreach (var b in boxes)
            list.Children.Add(b);
        var ok = new Button { Content = "Salin", IsDefault = true, Margin = new Thickness(0) };
        ok.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(new Button { Content = "Batal", IsCancel = true });
        buttons.Children.Add(ok);
        var text = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(text, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(text);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }
}
