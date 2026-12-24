using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VmControl;

public partial class ConsolePage : UserControl
{
    public ConsolePage() { InitializeComponent(); }

    // Perintah lama dipilih, supaya langsung tertimpa saat mengetik perintah berikutnya.
    void OnRun(object sender, RoutedEventArgs e) { Input.SelectAll(); }
    void OnInputKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Input.SelectAll(); }
}
