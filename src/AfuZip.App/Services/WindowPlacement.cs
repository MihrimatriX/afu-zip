using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace AfuZip.App.Services;

/// <summary>Pencerenin ekrandaki yeri ve boyu (fiziksel piksel); büyütülmüşken önceki boyu.</summary>
public sealed record WindowBounds(int X, int Y, int Width, int Height, bool Maximized);

/// <summary>
/// Ana pencere kapatıldığı yerde, aynı boyda (ya da büyütülmüş) açılır. İlk açılışta ekranın ortasındadır; kayıtlı yer
/// artık yoksa (ekran çıkarıldı, çözünürlük küçüldü) en yakın ekranın içine alınır.
/// </summary>
internal sealed partial class WindowPlacement
{
    // DIP
    private const int DefaultWidth = 1280, DefaultHeight = 820;
    private const int MinWidth = 520, MinHeight = 360;
    /// <summary>Windows'un pencerenin yanlarında ve altında bıraktığı görünmez kenar; yaslanmış pencere bu kadar taşar.</summary>
    private const int Frame = 8;

    private readonly Window _window;
    private readonly OverlappedPresenter _presenter;
    private RectInt32 _bounds;
    private bool _maximized;

    public WindowPlacement(Window window)
    {
        _window = window;
        _presenter = (OverlappedPresenter)window.AppWindow.Presenter;

        var saved = SettingsStore.Current.Window;
        _maximized = saved?.Maximized ?? false;
        _bounds = saved is { Width: > 0, Height: > 0 } ? Fit(saved) : Center();
        window.AppWindow.MoveAndResize(_bounds);
        ApplyMinimum();

        window.AppWindow.Changed += OnChanged;
        window.Closed += (_, _) => Save();
    }

    private double Scale => GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(_window)) / 96.0;

    /// <summary>Pencereyi gösterir; büyütülmüş kapatıldıysa büyütülmüş açar.</summary>
    public void Show()
    {
        if (_maximized)
            _presenter.Maximize();
        _window.Activate();
    }

    /// <summary>Araç çubuğu ve liste kullanılamayacak kadar küçülmesin. Ekranın ölçeği değişince yeniden çağrılır.</summary>
    public void ApplyMinimum()
    {
        var scale = Scale;
        _presenter.PreferredMinimumWidth = (int)(MinWidth * scale);
        _presenter.PreferredMinimumHeight = (int)(MinHeight * scale);
    }

    private RectInt32 Center()
    {
        var work = DisplayArea.GetFromWindowId(_window.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var scale = Scale;
        var width = Math.Min((int)(DefaultWidth * scale), work.Width * 9 / 10);
        var height = Math.Min((int)(DefaultHeight * scale), work.Height * 9 / 10);
        return new RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height);
    }

    private RectInt32 Fit(WindowBounds saved)
    {
        var rect = new RectInt32(saved.X, saved.Y, saved.Width, saved.Height);
        var work = DisplayArea.GetFromRect(rect, DisplayAreaFallback.Nearest).WorkArea;
        // Önce o ekrana geçer: ölçeği farklıysa Windows boyu kendisi değiştirir, asıl boy ondan sonra verilir.
        _window.AppWindow.Move(new PointInt32(Math.Clamp(rect.X, work.X, work.X + work.Width - 1), Math.Clamp(rect.Y, work.Y, work.Y + work.Height - 1)));
        var frame = (int)Math.Ceiling(Frame * Scale);
        var width = Math.Min(rect.Width, work.Width + 2 * frame);
        var height = Math.Min(rect.Height, work.Height + frame);
        return new RectInt32(
            Math.Clamp(rect.X, work.X - frame, work.X + work.Width + frame - width),
            Math.Clamp(rect.Y, work.Y, work.Y + work.Height + frame - height),
            width, height);
    }

    private void OnChanged(AppWindow sender, AppWindowChangedEventArgs e)
    {
        if (!e.DidPositionChange && !e.DidSizeChange && !e.DidPresenterChange)
            return;
        switch (_presenter.State)
        {
            case OverlappedPresenterState.Maximized:
                _maximized = true;
                break;
            case OverlappedPresenterState.Restored:
                _maximized = false;
                _bounds = new RectInt32(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
                break;
        }
    }

    private void Save()
    {
        var bounds = new WindowBounds(_bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, _maximized);
        if (bounds != SettingsStore.Current.Window)
            SettingsStore.Update(x => x.Window = bounds, notify: false);
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
}
