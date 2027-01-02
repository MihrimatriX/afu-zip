namespace AfuZip.Core;

/// <summary>Sıkıştırılacak verinin boyutları: sözlük ve iş parçacığı dağılımı buna göre seçilir.</summary>
/// <param name="LargestFile">En büyük dosya: zip her dosyayı ayrı sıkıştırdığından çekirdek payını o belirler.</param>
public readonly record struct CompressionInput(long TotalBytes, int Files, long LargestFile)
{
    public static CompressionInput Of(IEnumerable<SourceItem> sources)
    {
        long total = 0, largest = 0;
        var files = 0;
        foreach (var source in sources)
        {
            if (source.IsDirectory)
                continue;
            files++;
            total += source.Size;
            largest = Math.Max(largest, source.Size);
        }
        return new(total, files, largest);
    }

    /// <summary>Tek akış (tar, tek dosya).</summary>
    public static CompressionInput Single(long bytes) => new(bytes, 1, bytes);
}

/// <summary>Bir sıkıştırma işinde motora verilecek, donanıma ve veriye göre hesaplanmış ayarlar.</summary>
/// <param name="Threads">Motora verilecek iş parçacığı sayısı. Açıkça verilir: "on" denince 7-Zip ZS çekirdek sayısını
/// değil kendi üst sınırını kullanır (seviye 9'da 1,1 GB yerine 4,9 GB) ve sonuç bilgisayara göre değişir.</param>
/// <param name="ThreadsPerFile">Zip'te Zstandard: her dosyanın kodlayıcısına düşen iş parçacığı (<paramref name="Threads"/>
/// aynı anda sıkıştırılan dosya sayısıdır). Verilmezse motor her dosya için bütün çekirdekleri açar.</param>
/// <param name="MemoryLimit">Motorun aşmaması gereken bellek.</param>
/// <param name="Dictionary">Sözlük (PPMd'de model belleği); null: yöntemin sözlüğü yok ya da seviyeninki kullanılır.</param>
/// <param name="WordSize">Eşleşme uzunluğu (PPMd'de model derecesi); null: seviyeninki.</param>
/// <param name="BlockSize">7z'de LZMA2: ayrı iş parçacıklarının sıkıştırdığı parçaların boyu; null: motorunki (sözlüğün 4 katı).</param>
/// <param name="EstimatedMemory">Sıkıştırma sırasında beklenen bellek kullanımı.</param>
/// <param name="DecoderMemory">Arşivi açarken gereken bellek: büyük sözlük, arşivi açacak bilgisayarda da yer ister.</param>
public sealed record CompressionTuning(
    int Threads,
    int? ThreadsPerFile,
    long MemoryLimit,
    long? Dictionary,
    int? WordSize,
    long? BlockSize,
    long EstimatedMemory,
    long DecoderMemory);

/// <summary>
/// Preset'i bu bilgisayara uyarlar: sözlük veriden büyük olmaz, işin bütünü bellek sınırına sığar, sığmıyorsa önce iş
/// parçacığı, sonra sözlük küçülür. Bellek formülleri 7-Zip (MethodProps.cpp, Lzma2Enc.c), fast-lzma2 (radix_mf.c) ve
/// zstd'nin (clevels.h) kendi hesaplarından çıkarılıp ölçümle doğrulandı.
/// </summary>
public static class CompressionTuner
{
    private const long KB = 1L << 10, MB = 1L << 20, GB = 1L << 30;

    /// <summary>LZMA'nın sınırı 4 GB'tan biraz az; fast-lzma2'ninki 1 GB; PPMd'ninki 4 GB'tan az.</summary>
    public const long MaxLzmaDictionary = 3840 * MB, MaxFastLzma2Dictionary = GB, MaxPpmdMemory = 3840 * MB;

    /// <summary>Zip'te aynı anda sıkıştırılan her dosya için 7-Zip'in ayırdığı çıktı tamponu (ZipUpdate.cpp, kMemPerThread).</summary>
    private const long ZipBuffer = 64 * MB;

    /// <param name="threads">Kullanıcının verdiği sayı; null: tüm mantıksal işlemciler.</param>
    /// <param name="memoryLimit">Kullanıcının verdiği sınır; null: boş belleğe göre.</param>
    public static CompressionTuning Tune(CompressionPreset preset, CompressionInput input, SystemResources system,
        int? threads = null, long? memoryLimit = null)
    {
        input = new(Math.Max(0, input.TotalBytes), Math.Max(1, input.Files), Math.Clamp(input.LargestFile, 0, Math.Max(0, input.TotalBytes)));
        var budget = Math.Max(64 * MB, memoryLimit ?? system.CompressionBudget);
        var workers = Math.Clamp(threads ?? system.Threads, 1, 1024);

        if (preset.Stores)
            return new(workers, null, budget, null, null, null, 16 * MB, MB);

        return (preset.Method.ToUpperInvariant(), preset.Format == ArchiveFormat.Zip) switch
        {
            ("LZMA2", _) => TuneLzma2(preset, input.TotalBytes, budget, workers),
            ("FLZMA2", _) => TuneFastLzma2(preset, input.TotalBytes, budget, workers),
            ("LZMA", _) => TuneLzma(preset, input, budget, workers),
            ("PPMD", _) => TunePpmd(preset, input, budget, workers),
            ("ZSTD", true) => TuneZstdInZip(preset, input, budget, workers),
            ("ZSTD", false) => TuneZstd(preset, input.TotalBytes, budget, workers),
            ("BROTLI", _) => TuneSmallWindow(preset, budget, workers, preset.Level switch { >= 10 => 256 * MB, 9 => 96 * MB, _ => 32 * MB }),
            ("ZPAQ", _) => TuneZpaq(preset, budget, workers),
            // Deflate ve bzip2: pencere küçük, zip'te bellek tamponlara gider.
            (_, true) => TuneZip(preset, input, budget, workers),
            _ => TuneSmallWindow(preset, budget, workers, 16 * MB),
        };
    }

    /// <summary>LZMA/LZMA2 seviyelerinin 64 bit 7-Zip'teki sözlükleri: 1 → 256 KB, 5 → 32 MB, 7 → 128 MB, 9 → 256 MB.</summary>
    public static long DefaultDictionary(string method, int level) => method.ToUpperInvariant() switch
    {
        "LZMA" or "LZMA2" => level <= 4 ? 1L << (level * 2 + 16) : 1L << Math.Min(level + 20, 28),
        "FLZMA2" => level switch { <= 1 => MB, <= 3 => 2 * MB, 4 => 4 * MB, 5 => 16 * MB, 6 => 32 * MB, <= 8 => 64 * MB, _ => 128 * MB },
        "PPMD" => 1L << (Math.Clamp(level, 0, 9) + 19),
        _ => 0,
    };

    /// <summary>Kullanıcının seçebileceği en büyük sözlük; 0: yöntemin sözlük ayarı yok.</summary>
    public static long MaxDictionary(string method) => method.ToUpperInvariant() switch
    {
        "LZMA" or "LZMA2" => MaxLzmaDictionary,
        "FLZMA2" => MaxFastLzma2Dictionary,
        "PPMD" => MaxPpmdMemory,
        _ => 0,
    };

    /// <summary>Bir LZMA kodlayıcısının belleği (sözlük penceresi hariç): eşleşme ağacı, özet tablosu ve tamponlar.</summary>
    internal static long LzmaEncoderMemory(long dictionary, int level)
    {
        var binaryTree = level >= 5;
        var hash = (ulong)dictionary - 1;
        for (var shift = 1; shift <= 16; shift <<= 1)
            hash |= hash >> shift;
        hash >>= 1;
        if (hash >= 1 << 24)
            hash >>= 1;
        hash |= (1 << 16) - 1;
        if (!binaryTree)
            hash |= (256 << 10) - 1;
        return (long)(hash + 1) * 4 + dictionary * (binaryTree ? 8 : 4) + 8 * MB;
    }

    private static CompressionTuning TuneLzma2(CompressionPreset preset, long input, long budget, int workers)
    {
        var perBlock = preset.Level >= 5 ? 2 : 1; // bt4 eşleştirici blok başına iki iş parçacığı kullanır
        var target = Math.Max(1, workers / perBlock);
        var dictionary = LimitToInput(preset.Dictionary ?? DefaultDictionary("LZMA2", preset.Level), input, 64 * KB, MaxLzmaDictionary);

        // Tek blok bile sığmıyorsa sözlük küçülür.
        while (dictionary > MB && Lzma2Memory(dictionary, DefaultLzma2Block(dictionary), preset.Level, 1) > budget)
            dictionary = NextSmaller(dictionary, 64 * KB);

        // 7-Zip'in parçaları sözlüğün dört katı: 240 MB'lık bir iş seviye 5'te iki parça olur, 24 iş parçacığından yalnızca
        // dördü çalışır. Hızın önemli olduğu seviyelerde (6 ve altı) parça, bütün çekirdeklere iş düşecek kadar küçülür:
        // aynı iş 24 sn yerine 8,5 sn sürer, arşiv %1 büyür. 7 ve üstünde oran önce gelir.
        var block = DefaultLzma2Block(dictionary);
        long? customBlock = null;
        if (preset.Level <= 6 && target > 1)
        {
            if (preset.Format == ArchiveFormat.Xz)
            {
                // xz'de parça boyu verilemez; sözlük küçülür. 8 MB, xz -6'nın kendi sözlüğüdür.
                if (preset.Dictionary is null)
                    while (dictionary > 8 * MB && DefaultLzma2Block(dictionary) * target > input)
                        dictionary = NextSmaller(dictionary, 8 * MB);
                block = DefaultLzma2Block(dictionary);
            }
            else if (block * target > input)
            {
                var smaller = Math.Clamp(RoundUp((input + target - 1) / target), Math.Min(block, Math.Max(dictionary, 4 * MB)), block);
                if (smaller < block)
                    customBlock = block = smaller;
            }
        }

        var parallel = (int)Math.Clamp((input + block - 1) / block, 1, target);
        while (parallel > 1 && Lzma2Memory(dictionary, block, preset.Level, parallel) > budget)
            parallel--;

        return new(Math.Min(workers, parallel * perBlock), null, budget, dictionary, preset.WordSize, customBlock,
            Lzma2Memory(dictionary, block, preset.Level, parallel), dictionary + 16 * MB);
    }

    /// <summary>7-Zip'in LZMA2 parça boyu: sözlüğün dört katı, en az 1 MB, en çok 256 MB (sözlük daha büyükse o kadar).</summary>
    internal static long DefaultLzma2Block(long dictionary) =>
        RoundUp(Math.Max(Math.Clamp(dictionary * 4, MB, 256 * MB), dictionary));

    private static long RoundUp(long size) => (size + MB - 1) / MB * MB;

    private static long Lzma2Memory(long dictionary, long block, int level, int parallel) =>
        // Tek blokta kodlayıcı girdiyi akıştan okur (pencere); çok blokta her blok ve hazır çıktılar bellekte durur.
        parallel <= 1
            ? LzmaEncoderMemory(dictionary, level) + dictionary * 3 / 2
            : parallel * (LzmaEncoderMemory(dictionary, level) + block) + (parallel + parallel / 8 + 1) * block;

    private static CompressionTuning TuneLzma(CompressionPreset preset, CompressionInput input, long budget, int workers)
    {
        var zip = preset.Format == ArchiveFormat.Zip;
        long Memory(long d) => LzmaEncoderMemory(d, preset.Level) + d * 3 / 2 + (zip ? ZipBuffer : 0);

        // Zip'te her dosya ayrı kodlayıcı: sözlüğün en büyük dosyadan büyük olması gerekmez. 7z'de LZMA tek akıştır.
        var dictionary = LimitToInput(preset.Dictionary ?? DefaultDictionary("LZMA", preset.Level),
            zip ? input.LargestFile : input.TotalBytes, 64 * KB, MaxLzmaDictionary);
        while (dictionary > MB && Memory(dictionary) > budget)
            dictionary = NextSmaller(dictionary, 64 * KB);

        var perFile = preset.Level >= 5 ? 2 : 1;
        var parallel = zip ? (int)Math.Clamp(budget / Memory(dictionary), 1, Math.Clamp(workers / perFile, 1, input.Files)) : 1;
        return new(Math.Min(workers, parallel * perFile), null, budget, dictionary, preset.WordSize, null,
            parallel * Memory(dictionary), dictionary + 16 * MB);
    }

    private static CompressionTuning TuneFastLzma2(CompressionPreset preset, long input, long budget, int workers)
    {
        // Bütün iş parçacıkları tek sözlüğü paylaşır: bellek sözlükle büyür, çekirdek sayısıyla değil.
        long Memory(long d) => d * 7 + workers * 4L * MB;
        var dictionary = LimitToInput(preset.Dictionary ?? DefaultDictionary("FLZMA2", preset.Level), input, MB, MaxFastLzma2Dictionary);
        while (dictionary > MB && Memory(dictionary) > budget)
            dictionary = NextSmaller(dictionary, MB);
        return new(workers, null, budget, dictionary, preset.WordSize, null, Memory(dictionary), dictionary + 16 * MB);
    }

    private static CompressionTuning TunePpmd(CompressionPreset preset, CompressionInput input, long budget, int workers)
    {
        // Model belleği girdinin 16 katından fazlasını kullanamaz (PpmdEncoder.cpp); açarken aynı bellek gerekir.
        var zip = preset.Format == ArchiveFormat.Zip;
        var size = zip ? input.LargestFile : input.TotalBytes;
        var overhead = zip ? ZipBuffer : 16 * MB;
        var memory = Math.Min(preset.Dictionary ?? DefaultDictionary("PPMD", preset.Level), zip ? 256 * MB : MaxPpmdMemory);
        while (memory > MB && (memory / 16 > size || memory + overhead > budget))
            memory = NextSmaller(memory, MB);

        // PPMd tek iş parçacıklıdır; zip'te dosyalar yan yana sıkıştırılır.
        var parallel = zip ? (int)Math.Clamp(budget / (memory + overhead), 1, Math.Min(workers, input.Files)) : 1;
        return new(zip ? parallel : workers, null, budget, memory, preset.WordSize, null, parallel * (memory + overhead), memory + 16 * MB);
    }

    private static CompressionTuning TuneZstd(CompressionPreset preset, long input, long budget, int workers)
    {
        var parallel = workers;
        while (parallel > 1 && ZstdMemory(preset.Level, parallel, input) > budget)
            parallel--;
        return new(parallel, null, budget, null, null, null, ZstdMemory(preset.Level, parallel, input), ZstdDecoderMemory(preset.Level));
    }

    private static CompressionTuning TuneZstdInZip(CompressionPreset preset, CompressionInput input, long budget, int workers)
    {
        // Çok sayıda küçük dosya yan yana, tek büyük dosya bütün çekirdeklerle: pay, en büyük dosyanın toplamdaki payıdır.
        var share = input.TotalBytes > 0 ? (double)input.LargestFile / input.TotalBytes : 1;
        var perFile = Math.Clamp((int)Math.Round(workers * share), 1, workers);
        var files = Math.Clamp(workers / perFile, 1, input.Files);
        long Memory() => files * (ZstdMemory(preset.Level, perFile, input.LargestFile) + ZipBuffer);
        while (files > 1 && Memory() > budget)
            files--;
        while (perFile > 1 && Memory() > budget)
            perFile--;
        return new(files, perFile, budget, null, null, null, Memory(), ZstdDecoderMemory(preset.Level));
    }

    /// <summary>
    /// Zstandard bellek sınırı tanımaz: seviye 22'de 24 iş parçacığı 27 GB'ı geçer, bu yüzden sayı burada sınırlanır.
    /// Pencere, zincir ve özet tablosu (log2) seviyeye göre; iş boyu pencerenin dört katı.
    /// </summary>
    private static long ZstdMemory(int level, int workers, long input)
    {
        var (window, chain, hash) = ZstdLogs(level);
        var job = 4L << window;
        var jobs = (int)Math.Clamp((input + job - 1) / job, 1, workers);
        // Son iş kısmi olduğundan tampon girdiden büyük tutulmaz.
        var buffers = Math.Min(2 * job, 2 * input + MB);
        return jobs * ((4L << hash) + (4L << chain) + buffers + 20 * MB) + 32 * MB;
    }

    private static long ZstdDecoderMemory(int level) => (1L << ZstdLogs(level).Window) + 16 * MB;

    private static (int Window, int Chain, int Hash) ZstdLogs(int level) => level switch
    {
        <= 2 => (20, 16, 16),
        <= 4 => (21, 18, 18),
        <= 8 => (21, 20, 21),
        <= 16 => (22, 23, 23),
        <= 18 => (23, 23, 22),
        19 => (23, 24, 22),
        20 => (25, 25, 23),
        21 => (26, 26, 24),
        _ => (27, 27, 25),
    };

    private static CompressionTuning TuneZip(CompressionPreset preset, CompressionInput input, long budget, int workers)
    {
        var files = Math.Min(workers, input.Files);
        var tuning = TuneSmallWindow(preset, budget, files, ZipBuffer + 8 * MB);
        // Bellek yettiyse bütün iş parçacıkları verilir: bzip2 büyük dosyayı kendi içinde de böler.
        return tuning.Threads == files ? tuning with { Threads = workers } : tuning;
    }

    private static CompressionTuning TuneSmallWindow(CompressionPreset preset, long budget, int parallel, long perThread)
    {
        while (parallel > 1 && parallel * perThread > budget)
            parallel--;
        return new(parallel, null, budget, null, preset.WordSize, null, parallel * perThread, 16 * MB);
    }

    /// <summary>ZPAQ bellek kullanımı (zpaq / zpaqfranz): seviye 1 ~32 MB, 2 ~64 MB, 3 ~128 MB, 4 ~256 MB, 5 ~512 MB / iş parçacığı.</summary>
    private static CompressionTuning TuneZpaq(CompressionPreset preset, long budget, int workers)
    {
        var perThread = preset.Level switch
        {
            <= 1 => 32 * MB,
            2 => 64 * MB,
            3 => 128 * MB,
            4 => 256 * MB,
            _ => 512 * MB,
        };
        var parallel = workers;
        while (parallel > 1 && parallel * perThread > budget)
            parallel--;
        return new(parallel, null, budget, null, null, null, parallel * perThread, perThread + 16 * MB);
    }

    /// <summary>Veriden büyük sözlük yalnızca bellek harcar; 7-Zip'in kabul ettiği 2^n ya da 3·2^n boyuna yuvarlanır.</summary>
    private static long LimitToInput(long dictionary, long input, long minimum, long maximum)
    {
        dictionary = Math.Clamp(dictionary, minimum, maximum);
        if (input >= dictionary)
            return dictionary;
        var size = minimum;
        while (size < input)
            size = size + size / 2 >= input ? size + size / 2 : size * 2;
        return Math.Min(size, dictionary);
    }

    private static long NextSmaller(long size, long minimum)
    {
        var power = 64 * KB;
        while (power * 2 < size)
            power *= 2;
        // 2^n < size ≤ 2^(n+1): bir küçük basamak 3·2^(n-1), değilse 2^n.
        return Math.Max(minimum, power + power / 2 < size ? power + power / 2 : power);
    }
}
