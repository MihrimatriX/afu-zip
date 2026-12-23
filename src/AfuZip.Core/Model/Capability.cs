namespace AfuZip.Core;

[Flags]
public enum Capability
{
    None = 0,
    Read = 1,
    Write = 2,
    Encrypt = 4,
    Update = 8,
}

/// <param name="CurrentItem">Şu an işlenen dosyanın arşivdeki yolu; bilinmiyorsa null.</param>
/// <param name="FileNumber">Kaçıncı dosyada olunduğu (1'den başlar); 0: sayılmıyor.</param>
/// <param name="FileCount">İşlenecek dosya sayısı (klasörler hariç).</param>
public readonly record struct ArchiveProgress(long CompletedBytes, long TotalBytes, string? CurrentItem = null,
    int FileNumber = 0, int FileCount = 0)
{
    public double? Fraction => TotalBytes > 0 ? Math.Clamp((double)CompletedBytes / TotalBytes, 0, 1) : null;
}
