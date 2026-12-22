namespace AfuZip.Core;

/// <summary>Yeni arşivin parolasında biçimin koyduğu sınırlar.</summary>
public static class ArchivePasswordRules
{
    /// <summary>WinZip AES'in sınırı; 7z.dll de uzununu reddeder.</summary>
    private const int ZipMaxLength = 99;

    /// <summary>
    /// Parola bu biçimde kullanılamıyorsa kullanıcıya söylenecek neden, kullanılabiliyorsa null. Zip parolanın hangi
    /// karakter kodlamasıyla yazıldığını saklamaz: "şifre" başka bir programda açılmayabilir, bu yüzden 7-Zip ASCII
    /// dışı karakterleri kabul etmez.
    /// </summary>
    public static string? Problem(ArchiveFormat format, string password) => format switch
    {
        ArchiveFormat.Zip when password.Any(c => c is < ' ' or > '~') =>
            "Zip parolasında Türkçe harf (ç, ğ, ı, ö, ş, ü) olamaz. Başka bir parola yazın ya da 7z seçin.",
        ArchiveFormat.Zip when password.Length > ZipMaxLength => $"Zip parolası en çok {ZipMaxLength} karakter olabilir.",
        _ => null,
    };
}
