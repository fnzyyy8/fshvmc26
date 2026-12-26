using System.Windows.Controls;

namespace VmControl;

public partial class GuidePage : UserControl
{
    public GuidePage() { InitializeComponent(); }

    /// <summary>Bagian lain dibaca dari awal.</summary>
    void ToTop(object sender, SelectionChangedEventArgs e) => Reader?.ScrollToHome();
}
