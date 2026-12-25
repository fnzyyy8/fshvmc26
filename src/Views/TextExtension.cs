using System;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Markup;

namespace VmControl;

/// <summary>{v:Text Kunci}: teks dari kelas T yang berganti langsung saat bahasanya diganti.</summary>
public class TextExtension(string key) : MarkupExtension
{
    sealed class Source : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public string this[string key] => Lang.Text(key: key);
        public Source() { Lang.Changed += () => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName)); }
    }

    static readonly Source texts = new Source();

    public override object ProvideValue(IServiceProvider services)
    {
        _ = texts[key]; // binding menyembunyikan kesalahan, jadi kunci yang salah ditolak di sini
        return new Binding("[" + key + "]") { Source = texts, Mode = BindingMode.OneWay }.ProvideValue(services);
    }
}
