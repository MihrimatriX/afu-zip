namespace AfuZip.Core;

/// <summary>Kullanıcının seçebileceği bir sıkıştırma yöntemi.</summary>
/// <param name="Id">Motorun tanıdığı ad: "LZMA2", "ZSTD"...</param>
/// <param name="Hint">Ne zaman seçilir, birkaç sözcükle.</param>
/// <param name="DefaultLevel">Yöntem seçilince gelen seviye.</param>
public sealed record CompressionMethod(string Id, string Name, string Hint, int MinLevel, int MaxLevel, int DefaultLevel)
{
    public string Label => Hint.Length > 0 ? $"{Name} · {Hint}" : Name;

    /// <summary>Sözlük (PPMd'de model belleği) seçilebilir mi.</summary>
    public bool HasDictionary => CompressionTuner.MaxDictionary(Id) > 0;

    /// <summary>Kelime boyu aralığı (PPMd'de model derecesi); yöntemin böyle bir ayarı yoksa null.</summary>
    public (int Min, int Max)? WordRange => Id.ToUpperInvariant() switch
    {
        "LZMA" or "LZMA2" or "FLZMA2" => (5, 273),
        "PPMD" => (2, 32),
        "DEFLATE" => (3, 258),
        "DEFLATE64" => (3, 257),
        _ => null,
    };

    public override string ToString() => Label;
}

/// <summary>Uygulamanın sunduğu bütün yöntemler ve hangi biçimde kullanılabildikleri.</summary>
public static class CompressionMethods
{
    public static IReadOnlyList<CompressionMethod> All { get; } =
    [
        new("LZMA2", "LZMA2", "en küçük arşiv", 0, 9, 5),
        new("FLZMA2", "Fast LZMA2", "küçük ve hızlı", 0, 9, 7),
        new("LZMA", "LZMA", "eski 7-Zip'lerle uyumlu", 0, 9, 5),
        new("PPMD", "PPMd", "düz metin", 0, 9, 7),
        new("BZip2", "BZip2", "", 0, 9, 9),
        new("Deflate", "Deflate", "her yerde açılır", 0, 9, 6),
        new("Deflate64", "Deflate64", "", 0, 9, 6),
        new("ZSTD", "Zstandard", "hızlı, açması çok hızlı", 0, 22, 3),
        new("BROTLI", "Brotli", "web içeriği", 0, 11, 5),
        new("LZ4", "LZ4", "en hızlı", 0, 12, 1),
        new("LZ5", "LZ5", "hızlı ve dengeli", 0, 15, 1),
        new("LIZARD", "Lizard", "çok hızlı açma", 10, 49, 17),
        new("ZPAQ", "ZPAQ", "maksimum sıkıştırma, tekilleştirme", 0, 5, 3),
        new("Copy", "Sıkıştırma yok", "yalnızca paketle", 0, 0, 0),
    ];

    public static CompressionMethod? Find(string id) =>
        All.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ??
        (id.Equals("Store", StringComparison.OrdinalIgnoreCase) ? All[^1] : null);

    /// <param name="canWrite">Kurulu motorlar bu biçimi bu yöntemle yazabiliyor mu (SevenZipEngine.CanWrite).</param>
    public static IReadOnlyList<CompressionMethod> For(ArchiveFormat format, Func<ArchiveFormat, string, bool> canWrite)
    {
        string[] ids = format switch
        {
            ArchiveFormat.SevenZip => ["FLZMA2", "LZMA2", "ZSTD", "LZ4", "BROTLI", "PPMD", "LZMA", "BZip2", "LZ5", "LIZARD", "Copy"],
            ArchiveFormat.Zip => ["Deflate", "ZSTD", "LZMA", "PPMD", "BZip2", "Deflate64", "Copy"],
            ArchiveFormat.Zpaq => ["ZPAQ"],
            ArchiveFormat.GZip => ["Deflate"],
            ArchiveFormat.Xz => ["LZMA2"],
            ArchiveFormat.BZip2 => ["BZip2"],
            ArchiveFormat.Zstd => ["ZSTD"],
            ArchiveFormat.Lz4 => ["LZ4"],
            ArchiveFormat.Lz5 => ["LZ5"],
            ArchiveFormat.Lizard => ["LIZARD"],
            ArchiveFormat.Brotli => ["BROTLI"],
            _ => ["Copy"],
        };
        return [.. ids.Where(id => canWrite(format, id)).Select(id => Find(id)!)];
    }

    /// <summary>
    /// Arşivi başkasına gönderecek kullanıcının bilmesi gereken: seçilen birleşimi hangi programlar açamaz. Sorun yoksa null.
    /// Resmî 7-Zip 26.06 ile denendi.
    /// </summary>
    public static string? CompatibilityNote(ArchiveFormat format, string method) => (format, method.ToUpperInvariant()) switch
    {
        (ArchiveFormat.SevenZip, "ZSTD" or "BROTLI" or "LZ4" or "LZ5" or "LIZARD") =>
            $"{Find(method)!.Name} ile yapılan 7z'yi AFU Zip, NanaZip ve 7-Zip ZS açar; resmî 7-Zip açamaz.",
        (ArchiveFormat.Zip, not ("DEFLATE" or "COPY" or "STORE")) =>
            $"{Find(method)?.Name ?? method} ile yapılan zip'i güncel 7-Zip açar; eski programlar açamayabilir. En uyumlu yöntem Deflate.",
        _ => null,
    };
}
