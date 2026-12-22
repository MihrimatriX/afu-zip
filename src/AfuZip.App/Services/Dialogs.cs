using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AfuZip.App.Services;

/// <summary>Bütün diyaloglar buradan açılır: başlık marka yazı tipiyle, tema Ayarlar'daki seçimle aynı.</summary>
internal static class Dialogs
{
    /// <summary>Bir diyalog kapandı (hangi pencerede olduğu XamlRoot ile bellidir).</summary>
    public static event Action<XamlRoot>? Closed;

    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        dialog.TitleTemplate = (DataTemplate)Application.Current.Resources["DialogTitleTemplate"];
        // Diyalog pencere içeriğinin dışında, kendi katmanında açılır; temayı pencereden devralmaz.
        dialog.RequestedTheme = WindowTheme.Current;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            Closed?.Invoke(dialog.XamlRoot);
        }
    }
}
