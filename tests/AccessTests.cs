using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VmControl;
using Page = VmControl.Page;

/// <summary>Kemudahan akses: nama tombol tanpa tulisan, kontras, dan keyboard. Tanpa VM.</summary>
static partial class Tests
{
    /// <summary>Tombol yang terlihat tetapi tidak punya tulisan maupun nama untuk pembaca layar.</summary>
    static IEnumerable<string> Nameless(FrameworkElement page)
    {
        foreach (var b in Shown(page).OfType<ButtonBase>().Where(b => b.ActualWidth > 0 && b is not RepeatButton and not DataGridColumnHeader))
        {
            // Tombol kecil di dalam kontrol lain, misalnya panah ComboBox, sudah diwakili kontrolnya.
            if (b.TemplatedParent is Control owner && owner is not ContentControl and not ItemsControl || b.TemplatedParent is ComboBox or Expander or Wpf.Ui.Controls.TitleBar || b is Wpf.Ui.Controls.TitleBarButton)
                continue;
            if (AutomationProperties.GetName(b).Length == 0 && !Shown(b).OfType<TextBlock>().Any(t => t.Text.Any(char.IsLetterOrDigit)))
                yield return b.GetType().Name + " " + b.Name + " " + b.ToolTip + " di " + string.Join(" < ", Above(b).OfType<FrameworkElement>().Take(12).Select(x => x.GetType().Name + " " + x.Name));
        }
    }

    /// <summary>Isi daftar yang dibacakan sebagai nama kelas, karena tidak punya nama sendiri.</summary>
    static IEnumerable<string> Unread(FrameworkElement page) =>
        Shown(page).OfType<ListBoxItem>().Where(i => i.ActualWidth > 0 && AutomationProperties.GetName(i).Length == 0 && (i.Content == null || i.Content.ToString().Contains(i.Content.GetType().Name)))
            .Select(i => "isi daftar " + i.Content?.GetType().Name);

    static Color Over(Color top, Color bottom, double opacity = 1)
    {
        double a = top.A / 255.0 * opacity;
        byte mix(byte x, byte y) => (byte)Math.Round(x * a + y * (1 - a));
        return Color.FromRgb(mix(top.R, bottom.R), mix(top.G, bottom.G), mix(top.B, bottom.B));
    }

    /// <summary>Rumus WCAG: 1 berarti sama, 21 berarti hitam di atas putih.</summary>
    static double Contrast(Color a, Color b)
    {
        double part(byte x) => x / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        double light(Color c) => 0.2126 * part(c.R) + 0.7152 * part(c.G) + 0.0722 * part(c.B);
        double x = light(a), y = light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static Brush BackgroundOf(DependencyObject x) => x switch { Border b => b.Background, Panel p => p.Background, _ => null };

    /// <summary>Tulisan yang terlihat dengan kontras di bawah 4,5 : 1. Yang redup karena belum bisa dipakai tidak dihitung.</summary>
    static IEnumerable<string> Faint(FrameworkElement page, Action count)
    {
        foreach (var e in Shown(page).OfType<FrameworkElement>().Where(e => e.ActualWidth > 0 && e.IsEnabled))
        {
            var (text, brush) = e switch { TextBlock t => (t.Text, t.Foreground), TextBox t => (t.Text, t.Foreground), _ => ("", null) };
            if (!text.Any(char.IsLetterOrDigit) || brush is not SolidColorBrush ink)
                continue;
            var back = Colors.White;
            // Kotak TextBox digambar template-nya sendiri, jadi ada di bawah TextBox, bukan di atasnya.
            foreach (var x in Above(e).Reverse().Concat(e is TextBox ? Descendants(e).OfType<Border>().Take(1) : []))
                if (BackgroundOf(x) is SolidColorBrush b)
                    back = Over(b.Color, back, b.Opacity);
            count();
            var ratio = Contrast(Over(ink.Color, back, ink.Opacity * Above(e).OfType<UIElement>().Aggregate(e.Opacity, (o, x) => o * x.Opacity)), back);
            if (ratio < 4.5)
                yield return ratio.ToString("0.00") + " " + ink.Color + " di " + back + ": " + text.Split('\n')[0];
        }
    }

    static void ThemeContrast(string theme)
    {
        Color color(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;
        var page = color("SolidBackgroundFillColorBaseBrush");
        var backs = new Dictionary<string, Color> { ["halaman"] = page, ["kartu"] = Over(color("CardBackgroundFillColorDefaultBrush"), page) };
        var weak = new List<string>();
        void check(string name, Color ink, Color back)
        {
            if (Contrast(Over(ink, back), back) < 4.5)
                weak.Add(name + " " + Contrast(Over(ink, back), back).ToString("0.00"));
        }
        foreach (var (where, back) in backs)
            foreach (var key in new[] { "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush", "SystemFillColorCriticalBrush", "SystemFillColorCautionBrush" })
                check(key + " di " + where, color(key), back);
        foreach (var state in new[] { "", "PointerOver" }) // WPF UI sengaja memudarkan tulisannya selama ditekan
            check("tombol utama " + state, color("AccentButtonForeground" + state), Over(color("AccentButtonBackground" + state), page));
        Ok(weak.Count == 0, theme + ": kontras warna tema minimal 4,5 : 1 " + string.Join(", ", weak));
    }

    /// <summary>
    /// Menelusuri urutan Tab dari menu di jendela yang tidak pernah tampil di layar, tanpa memindahkan fokus pengguna.
    /// Memakai penghitung urutan milik WPF sendiri, yang tidak terbuka untuk umum.
    /// </summary>
    static void TabOrder(AppConfig config, bool ready, params (Page Page, string Button)[] wanted)
    {
        var main = new MainViewModel(new AppState(config, new FakeDialogs()), new Autostart(System.IO.Path.Combine(config.DataDir, "uji.lnk")));
        main.App.ShowStatus(ready ? S(In("toko", "toko-web", "exited")) : new VmStatus());
        var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 980, Height = 560 };
        window.Show();
        Action idle = () => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        var navigation = typeof(KeyboardNavigation).GetProperty("Current", hidden).GetValue(null);
        var next = typeof(KeyboardNavigation).GetMethod("GetNextTab", hidden);
        var group = typeof(KeyboardNavigation).GetMethod("GetGroupParent", hidden, new[] { typeof(DependencyObject), typeof(bool) });
        foreach (var (page, button) in wanted)
        {
            main.SelectedPage = page;
            idle();
            DependencyObject at = Shown(window.Menu).OfType<RadioButton>().First(b => b.IsChecked == true);
            var seen = new List<DependencyObject>();
            while (seen.Count < 200)
            {
                at = (DependencyObject)next.Invoke(navigation, new[] { at, group.Invoke(navigation, new object[] { at, true }), false });
                if (at == null || seen.Contains(at))
                    break;
                seen.Add(at);
            }
            var texts = seen.OfType<ButtonBase>().Select(b => b.Content as string ?? AutomationProperties.GetName(b)).ToList();
            Ok(texts.Contains(button), "Tab dari menu mencapai " + button + " di " + page + (texts.Contains(button) ? "" : ": " + string.Join(", ", seen.Select(x => x.GetType().Name + " " + (x as ContentControl)?.Content))));
            var missed = Shown((DependencyObject)Above(seen.OfType<ButtonBase>().First(b => button.Equals(b.Content))).OfType<UserControl>().First()).OfType<Wpf.Ui.Controls.Button>()
                .Where(b => b.IsEnabled && b.ActualWidth > 0 && b.Focusable && !seen.Contains(b)).Select(b => b.Content + " " + b.Name).ToList();
            Ok(missed.Count == 0, page + ": semua tombol yang terlihat bisa dicapai dengan Tab " + string.Join(", ", missed));
        }
        main.App.Shutdown(); // sebelum itu, X hanya menyembunyikan jendela
        window.Close();
    }
}
