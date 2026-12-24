using CommunityToolkit.Mvvm.ComponentModel;

namespace VmControl;

/// <summary>Dasar tiap halaman di menu kiri.</summary>
public abstract class PageViewModel : ObservableObject
{
    protected readonly AppState app;
    protected PageViewModel(AppState app) { this.app = app; }

    public bool IsSelected { get; private set; }

    /// <summary>Halaman terlihat oleh pengguna: dipilih di menu dan jendelanya terbuka.</summary>
    protected bool IsVisible { get { return IsSelected && app.WindowVisible; } }

    public void Select(bool on)
    {
        IsSelected = on;
        OnSelected();
    }

    protected virtual void OnSelected() { }
}
