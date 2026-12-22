namespace AfuZip.Core;

/// <summary>Kullanıcı codec yerine niyet seçer; preset bunu format ve ayarlara çevirir.</summary>
/// <param name="TarWrapped">true ise önce tar, sonra <paramref name="Format"/> ile sıkıştırılır (tar.zst gibi).</param>
/// <param name="Dictionary">Sözlük (PPMd'de model belleği), bayt; null: seviyenin varsayılanı. Bellek yetmezse küçülür (CompressionTuner).</param>
/// <param name="WordSize">LZMA'da "fast bytes", PPMd'de model derecesi; null: seviyenin varsayılanı.</param>
public sealed record CompressionPreset(
    string Id,
    string DisplayName,
    ArchiveFormat Format,
    string Method,
    int Level,
    bool Solid,
    string Description,
    bool TarWrapped = false,
    long? Dictionary = null,
    int? WordSize = null)
{
    // Yöntemler ve seviyeler ölçümle seçildi (docs/OLCUMLER.md). FLZMA2 standart LZMA2 akışı üretir: arşivleri 7-Zip,
    // WinRAR ve NanaZip de açar; farkı, bütün çekirdeklerin tek sözlüğü paylaşması.
    public static CompressionPreset Fast { get; } =
        new("fast", "Hızlı", ArchiveFormat.SevenZip, "ZSTD", 3, true, "En kısa sürede biter. Resmî 7-Zip açamaz.");

    public static CompressionPreset Balanced { get; } =
        new("balanced", "Dengeli", ArchiveFormat.SevenZip, "FLZMA2", 7, true, "Çoğu iş için doğru seçim.");

    public static CompressionPreset Maximum { get; } =
        new("max", "Maksimum", ArchiveFormat.SevenZip, "FLZMA2", 9, true, "Daha küçük arşiv, daha uzun süre.",
            Dictionary: 1L << 30, WordSize: 273);

    public static CompressionPreset Archive { get; } =
        new("ultra", "Arşivlik", ArchiveFormat.SevenZip, "LZMA2", 9, true, "En küçük arşiv; çok uzun sürebilir.",
            Dictionary: 2L << 30, WordSize: 273);

    public static CompressionPreset Share { get; } =
        new("share", "Paylaşım", ArchiveFormat.Zip, "Deflate", 6, false, "Her bilgisayarda açılan zip.");

    public static CompressionPreset Developer { get; } =
        new("dev", "Geliştirici", ArchiveFormat.Zstd, "ZSTD", 19, true, "Linux ve sunucular için tar.zst.", TarWrapped: true);

    public static IReadOnlyList<CompressionPreset> All { get; } = [Fast, Balanced, Maximum, Archive, Share, Developer];

    /// <summary>
    /// Sıkıştırmadan mı saklar? 7z ve zip'te seviye 0 "sakla" demektir (7-Zip arayüzündeki gibi); düz tar hiç
    /// sıkıştırmaz. gzip, xz, bzip2 ve zstd saklayamaz: onlarda 0 en hızlı seviyedir.
    /// </summary>
    public bool Stores =>
        Method.Equals("Copy", StringComparison.OrdinalIgnoreCase) || Method.Equals("Store", StringComparison.OrdinalIgnoreCase) ||
        Format == ArchiveFormat.Tar ||
        Level == 0 && Format is ArchiveFormat.SevenZip or ArchiveFormat.Zip;

    /// <summary>
    /// Ek motor (7-Zip ZS) yokken aynı niyetin resmî 7-Zip ile karşılığı: hızlı ZSTD → LZMA2 3, Dengeli → LZMA2 5,
    /// Maksimum → LZMA2 9. Sözlük ve kelime boyu yöntemin kendi varsayılanına döner.
    /// </summary>
    public CompressionPreset ToLzma2() => Method.Equals("LZMA2", StringComparison.OrdinalIgnoreCase)
        ? this
        : this with
        {
            Method = "LZMA2",
            Level = Level switch { <= 0 => 0, <= 3 => 3, <= 8 => 5, _ => 9 },
            Dictionary = null,
            WordSize = null,
        };

    /// <summary>
    /// Diyalogsuz sıkıştırma (sağ tık) için: kimliği verilen preset, kurulu motorların yapabildiğine uyarlanır.
    /// 7z.dll yoksa zip'e (yönetilen motor), ek motor yoksa 7z'de LZMA2'ye, tar.zst'de Dengeli'ye düşer.
    /// </summary>
    /// <param name="hasZstd">Ek motor (7-Zip ZS) var mı: Zstandard ve Fast LZMA2 yazabiliyor mu.</param>
    public static CompressionPreset ForEngines(string? id, bool hasSevenZip, bool hasZstd)
    {
        var preset = All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Balanced;
        if (!hasSevenZip)
            return preset.Format is ArchiveFormat.Zip ? preset : Share;
        if (hasZstd || preset.Method is not ("ZSTD" or "FLZMA2"))
            return preset;
        return (preset.Format == ArchiveFormat.SevenZip ? preset : Balanced).ToLzma2();
    }

    /// <summary>Hedef dosya adından preset çıkarır: .zip → Paylaşım, .tar.gz → tar + gzip, .7z → Dengeli.</summary>
    public static CompressionPreset ForPath(string archivePath)
    {
        var name = Path.GetFileName(archivePath).ToLowerInvariant();
        if (name.EndsWith(".tar.gz", StringComparison.Ordinal) || name.EndsWith(".tgz", StringComparison.Ordinal))
            return new("tar-gz", "tar.gz", ArchiveFormat.GZip, "Deflate", 6, true, "tar + gzip", TarWrapped: true);
        if (name.EndsWith(".tar.zst", StringComparison.Ordinal) || name.EndsWith(".tzst", StringComparison.Ordinal))
            return Developer;
        if (name.EndsWith(".tar.xz", StringComparison.Ordinal) || name.EndsWith(".txz", StringComparison.Ordinal))
            return new("tar-xz", "tar.xz", ArchiveFormat.Xz, "LZMA2", 6, true, "tar + xz", TarWrapped: true);
        if (name.EndsWith(".tar.bz2", StringComparison.Ordinal) || name.EndsWith(".tbz2", StringComparison.Ordinal))
            return new("tar-bz2", "tar.bz2", ArchiveFormat.BZip2, "BZip2", 9, true, "tar + bzip2", TarWrapped: true);

        return FormatSniffer.FromExtension(archivePath) switch
        {
            ArchiveFormat.Zip => Share,
            ArchiveFormat.Tar => new("tar", "TAR", ArchiveFormat.Tar, "Store", 0, false, "Sıkıştırmasız tar"),
            ArchiveFormat.SevenZip => Balanced,
            // Tek dosya sıkıştırıcıları: yalnızca bir dosya alır (klasör için tar.* kullanılır).
            ArchiveFormat.GZip => new("gz", "gzip", ArchiveFormat.GZip, "Deflate", 6, false, "Tek dosya, gzip"),
            ArchiveFormat.Xz => new("xz", "xz", ArchiveFormat.Xz, "LZMA2", 6, false, "Tek dosya, xz"),
            ArchiveFormat.BZip2 => new("bz2", "bzip2", ArchiveFormat.BZip2, "BZip2", 9, false, "Tek dosya, bzip2"),
            ArchiveFormat.Zstd => new("zst", "zstd", ArchiveFormat.Zstd, "ZSTD", 9, false, "Tek dosya, Zstandard"),
            ArchiveFormat.Wim => new("wim", "WIM", ArchiveFormat.Wim, "Copy", 0, false, "Windows görüntüsü"),
            var other => throw new NotSupportedException($"'{Path.GetExtension(archivePath)}' uzantısı için preset yok ({other.DisplayName()})."),
        };
    }
}
