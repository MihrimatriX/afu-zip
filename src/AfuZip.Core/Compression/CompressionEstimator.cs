namespace AfuZip.Core;

/// <param name="InputBytes">Sıkıştırılacak toplam boyut.</param>
/// <param name="EstimatedBytes">Tahmini arşiv boyutu.</param>
/// <param name="AlreadyCompressedBytes">Zaten sıkıştırılmış içerik (video, jpg, zip...): neredeyse hiç küçülmez.</param>
/// <param name="Tuning">İşin gerçekten kullanacağı iş parçacığı, sözlük ve bellek.</param>
public sealed record CompressionEstimate(long InputBytes, long EstimatedBytes, TimeSpan EstimatedTime, int Files,
    long AlreadyCompressedBytes, CompressionTuning Tuning)
{
    public double Ratio => InputBytes > 0 ? (double)EstimatedBytes / InputBytes : 1;
}

/// <summary>
/// Sıkıştırma diyaloğu için kaba boyut ve süre tahmini: dosyalar uzantıya göre gruplanır (metin, ikili,
/// ham medya, zaten sıkıştırılmış) ve her grup için yöntem/seviyeye göre tipik oran ve hız kullanılır.
/// Amaç doğru sayı değil, doğru karar: "Maksimum 4 dakika sürer ama yalnızca %3 kazandırır" gibi.
/// </summary>
public static class CompressionEstimator
{
    private enum Kind
    {
        Text,
        Binary,
        RawMedia,
        Compressed,
        Other,
    }

    private static readonly Dictionary<string, Kind> Kinds = Build();

    /// <param name="system">null: bu bilgisayar.</param>
    public static CompressionEstimate Estimate(IReadOnlyList<SourceItem> sources, CompressionPreset preset, int? threads = null,
        long? memoryLimit = null, SystemResources? system = null)
    {
        var tuning = CompressionTuner.Tune(preset, CompressionInput.Of(sources), system ?? SystemResources.Current(), threads, memoryLimit);
        var speed = Speed(preset, tuning) * 1024 * 1024;
        long input = 0, output = 0, compressed = 0;
        var files = 0;
        var seconds = 0.0;

        foreach (var source in sources)
        {
            if (source.IsDirectory)
                continue;
            files++;
            input += source.Size;

            var kind = Kinds.GetValueOrDefault(Path.GetExtension(source.EntryName), Kind.Other);
            if (kind == Kind.Compressed)
                compressed += source.Size;

            output += (long)(source.Size * Ratio(kind, preset, tuning));
            // Sıkıştırılmış veride kodlayıcı eşleşme bulamaz ve daha hızlı geçer.
            seconds += source.Size / (kind == Kind.Compressed && !preset.Stores ? speed * 1.8 : speed);
        }

        // Solid modda çok sayıda küçük benzer dosya birlikte daha iyi sıkışır; dosya başına başlık yükü de var.
        if (preset.Solid && files > 50)
            output = (long)(output * 0.92);
        output += files * (preset.Format == ArchiveFormat.Zip ? 80L : 24L);

        return new CompressionEstimate(input, Math.Min(output, input + files * 100L), TimeSpan.FromSeconds(seconds), files, compressed, tuning);
    }

    private static double Ratio(Kind kind, CompressionPreset preset, CompressionTuning tuning)
    {
        if (preset.Stores)
            return 1;

        return (kind, Family(preset)) switch
        {
            (Kind.Compressed, _) => 0.99,
            (Kind.Text, "zpaq") => preset.Level switch { <= 1 => 0.24, 2 => 0.18, 3 => 0.14, 4 => 0.12, _ => 0.10 },
            (Kind.Text, "lzma") => 0.16 * Lzma(preset, tuning),
            (Kind.Text, "zstd") => preset.Level >= 15 ? 0.17 : 0.25,
            (Kind.Text, "lz4") => 0.42,
            (Kind.Text, _) => 0.28,
            (Kind.Binary, "zpaq") => preset.Level switch { <= 1 => 0.46, 2 => 0.38, 3 => 0.33, 4 => 0.30, _ => 0.27 },
            (Kind.Binary, "lzma") => 0.34 * Lzma(preset, tuning), // BCJ filtresiyle
            (Kind.Binary, "zstd") => preset.Level >= 15 ? 0.40 : 0.48,
            (Kind.Binary, "lz4") => 0.62,
            (Kind.Binary, _) => 0.50,
            (Kind.RawMedia, "zpaq") => preset.Level >= 4 ? 0.42 : 0.52,
            (Kind.RawMedia, "lzma") => 0.55 * Lzma(preset, tuning),
            (Kind.RawMedia, "lz4") => 0.8,
            (Kind.RawMedia, _) => 0.65,
            (_, "zpaq") => preset.Level >= 4 ? 0.48 : 0.56,
            (_, "lzma") => 0.57 * Lzma(preset, tuning),
            (_, "lz4") => 0.8,
            _ => 0.68,
        };
    }

    /// <summary>
    /// LZMA ailesinde seviyenin ve sözlüğün payı (docs/OLCUMLER.md): seviye tek başına birkaç puan kazandırır, asıl farkı
    /// verinin tamamını gören büyük sözlük yapar (Maksimum, Dengeli'den %20 küçük). Küçük işte sözlük veri kadar olur, fark kapanır.
    /// </summary>
    private static double Lzma(CompressionPreset preset, CompressionTuning tuning) =>
        preset.Level switch { <= 5 => 1.04, <= 8 => 1, _ => 0.97 }
        * (tuning.Dictionary > 128L << 20 ? 0.84 : 1)
        * (preset.Method.Equals("LZMA2", StringComparison.OrdinalIgnoreCase) && preset.Level >= 9 ? 0.99 : 1);

    /// <summary>
    /// MB/sn. Değerler Ryzen 9 5900X'te (24 iş parçacığı) program dosyaları ve Silesia kümesiyle ölçülen hızların iş
    /// parçacığına bölünmüş hali (docs/OLCUMLER.md); başka işlemcide kabaca orantılıdır.
    /// </summary>
    private static double Speed(CompressionPreset preset, CompressionTuning tuning)
    {
        if (preset.Stores)
            return 700;

        var level = preset.Level;
        var threads = tuning.Threads * (tuning.ThreadsPerFile ?? 1);
        var perThread = preset.Method.ToUpperInvariant() switch
        {
            "FLZMA2" => level switch { <= 3 => 3.0, <= 5 => 2.4, <= 7 => 1.7, _ => 0.95 },
            "LZMA2" or "LZMA" => level switch { <= 2 => 6.5, <= 4 => 3.5, <= 6 => 1.8, _ => 1.7 },
            "ZSTD" => level switch { <= 3 => 60, <= 9 => 8, <= 15 => 2.5, <= 19 => 1.0, _ => 0.6 },
            "LZ4" or "LZ5" or "LIZARD" => 60,
            "BROTLI" => level switch { <= 4 => 20, <= 6 => 5, <= 9 => 0.6, _ => 0.17 },
            "DEFLATE" or "DEFLATE64" => level switch { <= 5 => 8, <= 7 => 5, _ => 1.2 },
            "BZIP2" => level switch { <= 6 => 1.5, _ => 0.55 },
            "ZPAQ" => level switch { <= 1 => 35, 2 => 10, 3 => 3.0, 4 => 0.8, _ => 0.18 },
            _ => 2.0,
        };
        // Tek akışta çalışan yöntemler: iş parçacığı sayısı hızlandırmaz, ama işlemci de paylaşılmadığından biri daha hızlıdır.
        var single = (preset.Method.ToUpperInvariant(), preset.Format) switch
        {
            ("PPMD", not ArchiveFormat.Zip) => 6.0,
            ("DEFLATE", ArchiveFormat.GZip) => level switch { <= 5 => 40.0, <= 7 => 25.0, _ => 8.0 },
            _ => 0,
        };
        return Math.Min(single > 0 ? single : perThread * threads, 450);
    }

    private static string Family(CompressionPreset preset) => preset.Method.ToUpperInvariant() switch
    {
        "ZPAQ" => "zpaq",
        "LZMA" or "LZMA2" or "FLZMA2" or "PPMD" => "lzma",
        "ZSTD" or "BROTLI" => "zstd",
        "LZ4" or "LZ5" or "LIZARD" => "lz4",
        "DEFLATE" or "DEFLATE64" => "deflate",
        "BZIP2" => "bzip2",
        _ => "other",
    };

    private static Dictionary<string, Kind> Build()
    {
        var map = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        void Add(Kind kind, string extensions)
        {
            foreach (var extension in extensions.Split(' '))
                map["." + extension] = kind;
        }

        Add(Kind.Text, "txt md log csv tsv json xml html htm css js ts tsx jsx cs cpp c h hpp py java kt go rs rb php sql yml yaml ini " +
                       "toml cfg conf xaml csproj sln props targets shader hlsl glsl cginc svg srt vtt tex rtf ps1 sh bat cmd " +
                       "meta unity prefab asset mat anim controller uasset-txt");
        Add(Kind.Binary, "exe dll so dylib pdb obj o lib a msi sys bin dat db sqlite class wasm ttf otf uasset umap pak bundle");
        Add(Kind.RawMedia, "bmp tga tif tiff psd raw dng wav aiff exr hdr dds ico cur");
        Add(Kind.Compressed, "jpg jpeg png gif webp avif heic heif jxl mp3 m4a aac ogg opus flac mp4 m4v mkv webm mov avi wmv " +
                             "zip 7z rar gz tgz xz txz bz2 zst lz4 cab jar apk aab ipa docx xlsx pptx odt ods epub nupkg vsix pdf " +
                             "woff woff2 unitypackage");
        return map;
    }
}
