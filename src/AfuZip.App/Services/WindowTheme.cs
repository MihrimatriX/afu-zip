using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace AfuZip.App.Services;

/// <summary>Ayarlardaki temayı pencereye uygular (Sistem / Açık / Koyu).</summary>
internal static class WindowTheme
{
    private static readonly ConditionalWeakTable<Window, FrameworkElement> Watched = [];

    public static ElementTheme Current => SettingsStore.Current.Theme switch
    {
        ThemeChoice.Light => ElementTheme.Light,
        ThemeChoice.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    /// <summary>
    /// Diyalog açılabilsin diye içeriğin yüklenmesini bekler: yeni açılan pencerenin XamlRoot'u bir süre boştur
    /// (sağ tıkla parolalı arşiv çıkarılınca parola, pencereden önce sorulabilir).
    /// </summary>
    public static async Task<XamlRoot?> WhenReadyAsync(Window? window)
    {
        if (window?.Content is not FrameworkElement root)
            return null;
        if (!root.IsLoaded || root.XamlRoot is null)
        {
            var loaded = new TaskCompletionSource();
            root.Loaded += (_, _) => loaded.TrySetResult();
            await loaded.Task;
        }
        return root.XamlRoot;
    }

    public static void Apply(Window window)
    {
        var theme = Current;
        if (window.Content is FrameworkElement root)
            root.RequestedTheme = theme;

        // Simge durumuna küçült / kapat düğmelerini sistem çizer; uygulama teması sistemden farklıysa onlara da
        // söylenir (yoksa koyu temada siyah simgeler kalır).
        var bar = window.AppWindow.TitleBar;
        bar.PreferredTheme = theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
        // Standart başlık çubuğunu (ilerleme penceresi) bütünüyle sistem çizer; vurgu rengi ayarına da kendisi uyar.
        if (!window.ExtendsContentIntoTitleBar)
            return;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;

        if (window.Content is not FrameworkElement content)
            return;
        // "Sistem" seçiliyken Windows'un teması uygulama açıkken de değişebilir.
        if (Watched.TryAdd(window, content))
            content.ActualThemeChanged += (_, _) => PaintButtons(window.AppWindow?.TitleBar, content);
        PaintButtons(bar, content);
    }

    /// <summary>Açık zeminde koyu, koyu zeminde açık simge. Yüksek karşıtlıkta renkler sistemindir (null).</summary>
    private static void PaintButtons(AppWindowTitleBar? bar, FrameworkElement content)
    {
        if (bar is null)
            return;
        var system = new AccessibilitySettings().HighContrast;
        var dark = content.ActualTheme == ElementTheme.Dark;
        Color? Pick(byte alpha, byte light) =>
            system ? null : dark ? Color.FromArgb(alpha, 255, 255, 255) : Color.FromArgb(alpha, light, light, light);

        bar.ButtonForegroundColor = Pick(255, 27);
        bar.ButtonHoverForegroundColor = Pick(255, 27);
        bar.ButtonPressedForegroundColor = Pick(255, 27);
        bar.ButtonInactiveForegroundColor = system ? null : dark ? Color.FromArgb(255, 150, 156, 170) : Color.FromArgb(255, 110, 116, 130);
        bar.ButtonHoverBackgroundColor = Pick(24, 0);
        bar.ButtonPressedBackgroundColor = Pick(40, 0);
    }
}
