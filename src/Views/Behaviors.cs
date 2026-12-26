using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace VmControl;

/// <summary>Menampilkan TextLog di TextBox dengan menambah barisnya saja, bukan mengganti seluruh teks.</summary>
public static class LogText
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.RegisterAttached("Source", typeof(TextLog), typeof(LogText), new PropertyMetadata(null, OnSource));
    public static void SetSource(DependencyObject o, TextLog v) => o.SetValue(SourceProperty, v);
    public static TextLog GetSource(DependencyObject o) => (TextLog)o.GetValue(SourceProperty);

    static void OnSource(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        // Sumbernya satu per kotak selama aplikasi hidup, jadi tidak perlu dilepas.
        var box = (TextBox)o;
        var log = (TextLog)e.NewValue;
        if (log == null)
            return;
        box.Text = log.Text;
        box.ScrollToEnd();
        log.Appended += line => { box.AppendText(line); box.ScrollToEnd(); };
        log.Replaced += () =>
        {
            var text = log.Text;
            if (box.Text == text)
                return;
            bool bottom = box.VerticalOffset + box.ViewportHeight >= box.ExtentHeight - 30;
            double at = box.VerticalOffset;
            box.Text = text;
            if (bottom)
                box.ScrollToEnd();
            else
                box.ScrollToVerticalOffset(at);
        };
    }
}

/// <summary>Tombol yang membuka ContextMenu miliknya saat ditekan.</summary>
public static class DropDown
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(DropDown), new PropertyMetadata(false, OnChanged));
    public static void SetOn(DependencyObject o, bool v) => o.SetValue(OnProperty, v);
    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);

    static void OnChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue)
            return;
        ((ButtonBase)o).Click += (s, a) =>
        {
            var button = (ButtonBase)s;
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.Placement = PlacementMode.Bottom;
            button.ContextMenu.DataContext = button.DataContext;
            button.ContextMenu.IsOpen = true;
        };
    }
}

/// <summary>
/// ListBox yang mengikuti baris terbaru. Menggulir ke atas berarti sedang membaca: berhenti mengikuti sampai kembali ke bawah.
/// </summary>
public static class FollowTail
{
    public static readonly DependencyProperty FollowProperty = DependencyProperty.RegisterAttached("Follow", typeof(bool?), typeof(FollowTail),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnFollow));
    public static void SetFollow(DependencyObject o, bool? v) => o.SetValue(FollowProperty, v);
    public static bool? GetFollow(DependencyObject o) => (bool?)o.GetValue(FollowProperty);

    static void OnFollow(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var list = (ListBox)o;
        if (e.OldValue == null)
            Attach(list);
        if (GetFollow(list) == true)
            ScrollToEnd(list);
    }

    static void Attach(ListBox list)
    {
        Action stop = () => list.SetCurrentValue(FollowProperty, (bool?)false);
        list.PreviewMouseWheel += (s, e) => { if (e.Delta > 0) stop(); };
        list.PreviewKeyDown += (s, e) => { if (e.Key == Key.Up || e.Key == Key.PageUp || e.Key == Key.Home) stop(); };
        list.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((s, e) => stop()));
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) =>
        {
            if (e.VerticalChange > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 2)
                list.SetCurrentValue(FollowProperty, (bool?)true);
        }));
        bool waiting = false; // satu kali gulir untuk banyak baris sekaligus
        ((INotifyCollectionChanged)list.Items).CollectionChanged += (s, e) =>
        {
            if (waiting || GetFollow(list) != true)
                return;
            waiting = true;
            list.Dispatcher.BeginInvoke(new Action(() => { waiting = false; if (GetFollow(list) == true) Scroll(list); }), DispatcherPriority.Background);
        };
    }

    static void ScrollToEnd(ListBox list) => list.Dispatcher.BeginInvoke(new Action(() => Scroll(list)), DispatcherPriority.Background);

    static void Scroll(ListBox list)
    {
        var sv = list.Template == null ? null : list.Template.FindName("sv", list) as ScrollViewer;
        if (sv != null)
            sv.ScrollToEnd();
    }
}
