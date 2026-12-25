using System;
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace VmControl;

/// <summary>Tampilan WPF UI: terang atau gelap mengikuti Windows, dengan warna hijau VM Control.</summary>
static class Look
{
    static readonly Color Green = Color.FromRgb(0x0B, 0x6E, 0x63);

    public static void AddTo(Application app)
    {
        var all = app.Resources.MergedDictionaries;
        all.Add(new ThemesDictionary { Theme = ApplicationTheme.Light });
        all.Add(new ControlsDictionary());
        all.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VMControl;component/Views/Theme.xaml") });
        ApplicationAccentColorManager.Apply(Green, ApplicationTheme.Light);
        ApplicationThemeManager.Changed += (theme, _) =>
        {
            if (theme != ApplicationTheme.HighContrast)
                ApplicationAccentColorManager.Apply(Green, theme);
        };
    }

    public static void Use(ApplicationTheme theme) => ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, false);

    public static void FollowWindows(Window window) => SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, false);
}
