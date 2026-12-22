namespace AfuZip.Core;

/// <summary>Yanlış yazılan parola işi başarısız yapmaz: iş yeniden çalışır, parola yeniden sorulur.</summary>
public static class PasswordRetry
{
    /// <param name="rejections">Şimdiye kadar reddedilen parola sayısı; artmadıysa başarısızlığın nedeni parola değildir.</param>
    /// <param name="nothingDone">
    /// Dosya adları şifresizse motor yanlış parolayı istisnayla değil, hiçbir dosyası çıkmamış bir sonuçla bildirir.
    /// Bir kısmı çıktıysa yeniden denenmez; çıkanlar ikinci kez yazılırdı.
    /// </param>
    /// <exception cref="ArchivePasswordException">Parola girilmedi (WasProvided = false) ya da yeniden sorulamıyor.</exception>
    public static async Task<T> RunAsync<T>(Func<int> rejections, Func<Task<T>> work, Func<T, bool>? nothingDone = null)
    {
        while (true)
        {
            var before = rejections();
            try
            {
                // Bağlam korunur: arayüzden başlayan iş yeniden denenirken de arayüz thread'inde kalır.
                var result = await work();
                if (nothingDone?.Invoke(result) != true || rejections() == before)
                    return result;
            }
            catch (ArchivePasswordException ex) when (ex.WasProvided && rejections() != before)
            {
            }
        }
    }
}
