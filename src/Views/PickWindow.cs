using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Ui = Wpf.Ui.Controls;

namespace VmControl;

/// <summary>Daftar centang sederhana.</summary>
public class PickWindow : DialogWindow
{
    readonly CheckBox[] boxes;
    public int[] Chosen => Enumerable.Range(0, boxes.Length).Where(i => boxes[i].IsChecked == true).ToArray();

    public PickWindow(string title, string[] items) : base(560)
    {
        boxes = items.Select(i => new CheckBox { Content = new TextBlock { Text = i } }).ToArray();
        var list = new StackPanel { Margin = new Thickness(24, 12, 24, 0) };
        list.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        foreach (var b in boxes)
            list.Children.Add(b);
        Body(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        AddButton("Batal", false, Ui.ControlAppearance.Secondary, false);
        AddButton("Salin", true, Ui.ControlAppearance.Primary, true);
    }
}
