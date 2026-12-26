using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <summary>Dasar tiap halaman di menu kiri.</summary>
public abstract class PageViewModel : ObservableObject
{
    protected readonly AppState app;
    protected PageViewModel(AppState app)
    {
        this.app = app;
        app.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(AppState.IsIdle)) OnPropertyChanged(nameof(IsIdle)); };
    }

    /// <summary>Tidak ada pekerjaan berjalan. Syarat setiap perintah yang mengubah sesuatu.</summary>
    public bool IsIdle => app.IsIdle;
    protected void LockWhileBusy(params IRelayCommand[] commands) => app.LockWhileBusy(commands);

    public bool IsSelected { get; private set; }

    /// <summary>Halaman terlihat oleh pengguna: dipilih di menu dan jendelanya terbuka.</summary>
    protected bool IsVisible => IsSelected && app.WindowVisible;

    public void Select(bool on)
    {
        IsSelected = on;
        OnSelected();
    }

    protected virtual void OnSelected() { }
}
