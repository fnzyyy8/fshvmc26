using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace VmControl;

/// <summary>Hijau berjalan, kuning disiapkan atau bermasalah, abu-abu berhenti, merah error.</summary>
public class HealthBrush : IValueConverter
{
    static readonly Brush Ok = Frozen.Brush("#2E9E5B"), Bad = Frozen.Brush("#CF3A30"), Warn = Frozen.Brush("#D98A00"), Off = Frozen.Brush("#9AA5B1");

    public object Convert(object value, Type type, object parameter, CultureInfo culture) => value switch
    {
        Health.Ok => Ok,
        Health.Bad => Bad,
        Health.Warn => Warn,
        _ => Off
    };
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public class LogBrush : IValueConverter
{
    static readonly Brush Normal = Frozen.Brush("#DCE4EC"), Warn = Frozen.Brush("#F0C674"), Error = Frozen.Brush("#FF8F87");

    public object Convert(object value, Type type, object parameter, CultureInfo culture) => value switch
    {
        LogLevel.Error => Error,
        LogLevel.Warn => Warn,
        _ => Normal
    };
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Urutan Page sama dengan urutan halaman di Tabs.</summary>
public class PageIndex : IValueConverter
{
    public object Convert(object value, Type type, object parameter, CultureInfo culture) => (int)(Page)value;
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => (int)value < 0 ? Binding.DoNothing : (Page)(int)value;
}

/// <summary>Tombol menu yang halamannya (parameter) sedang dipilih.</summary>
public class IsPage : IValueConverter
{
    public object Convert(object value, Type type, object parameter, CultureInfo culture) => Equals(value, parameter);
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => value is true ? parameter : Binding.DoNothing;
}

/// <summary>Disembunyikan jika teksnya kosong.</summary>
public class ShowText : IValueConverter
{
    public object Convert(object value, Type type, object parameter, CultureInfo culture) => string.IsNullOrEmpty(value as string) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public class HasText : IValueConverter
{
    public object Convert(object value, Type type, object parameter, CultureInfo culture) => !string.IsNullOrEmpty(value as string);
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

static class Frozen
{
    public static Brush Brush(string color)
    {
        var b = (Brush)new BrushConverter().ConvertFromString(color);
        b.Freeze();
        return b;
    }
}
