using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AfuZip.App.Services;

/// <summary>Bütün diyaloglar buradan açılır: tema Ayarlar'daki seçimle aynı olur, açık olup olmadıkları bilinir.</summary>
internal static class Dialogs
{
    /// <summary>Bir diyalog kapandı (hangi pencerede olduğu XamlRoot ile bellidir).</summary>
    public static event Action<XamlRoot>? Closed;

    private static int s_open;

    /// <summary>Kullanıcıya bir şey soruluyor (parola, onay); üstüne pencere açılmamalı.</summary>
    public static bool IsOpen => s_open > 0;

    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        // Diyalog pencere içeriğinin dışında, kendi katmanında açılır; temayı pencereden devralmaz.
        dialog.RequestedTheme = WindowTheme.Current;
        s_open++;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            s_open--;
            Closed?.Invoke(dialog.XamlRoot);
        }
    }
}
