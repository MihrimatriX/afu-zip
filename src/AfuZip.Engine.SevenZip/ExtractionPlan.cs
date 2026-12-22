using System.Globalization;
using AfuZip.Core;

namespace AfuZip.Engine.SevenZip;

/// <summary>
/// Çıkarma ve test işini bağımsız parçalara böler: zip'te her dosya, 7z'de her blok kendi başına açılabilir. 7-Zip bunları
/// tek iş parçacığında sırayla açar; parçalar ayrı arşiv nesneleriyle yan yana açılınca 24 çekirdekli makinede PPMd'li bir
/// zip'in testi 33 sn yerine 5 sn sürer.
/// </summary>
/// <param name="Chunks">Her biri artan sıralı girdi indeksleri; büyükten küçüğe.</param>
internal sealed record ExtractionPlan(IReadOnlyList<uint[]> Chunks, int Workers, long TotalBytes)
{
    private const long MB = 1L << 20;

    /// <summary>Bundan küçük işte arşivi ayrıca açmanın bedeli kazancı geçer.</summary>
    private const long MinimumBytes = 8 * MB;
    private const int MinimumFiles = 200;
    private const int MaxFilesPerChunk = 256;

    /// <param name="indices">Sıralı ve tekil; null: tüm girdiler.</param>
    /// <returns>null: bölünemez ya da bölmeye değmez, sıralı yol kullanılır.</returns>
    public static ExtractionPlan? Create(ArchiveFormat format, IReadOnlyList<ArchiveEntry> entries, uint[]? indices, int threads,
        long memoryBudget)
    {
        if (threads < 2 || format is not (ArchiveFormat.Zip or ArchiveFormat.SevenZip))
            return null;

        long total = 0;
        var files = 0;
        var selected = new List<ArchiveEntry>(indices?.Length ?? entries.Count);
        foreach (var entry in indices is null ? entries : indices.Select(i => entries[(int)i]))
        {
            // Parola sorulması, denenmesi ve reddedilmesi tek sıradan yürür.
            if (entry.IsEncrypted)
                return null;
            selected.Add(entry);
            if (entry.IsDirectory)
                continue;
            files++;
            total += entry.Size;
        }
        if (total < MinimumBytes && files < MinimumFiles)
            return null;

        var chunks = format == ArchiveFormat.Zip ? SplitByFile(selected, total, threads) : SplitByBlock(selected);
        if (chunks.Count < 2)
            return null;

        var workers = Math.Min(threads, chunks.Count);
        if (format == ArchiveFormat.SevenZip)
        {
            // Her blok kendi sözlüğünü ister: 1 GB sözlüklü 24 bloğu yan yana açmak belleği doldurur.
            var memory = selected.Select(e => e.Method).Distinct().Max(DecoderMemory);
            workers = (int)Math.Min(workers, memoryBudget / memory);
            if (workers < 2)
                return null;
        }

        return new([.. chunks.OrderByDescending(c => c.Bytes).Select(c => c.Indices.ToArray())], workers, total);
    }

    /// <summary>
    /// Girdilerden ikisi aynı dosyaya mı yazılacak (büyük/küçük harf farkı, "a." ile "a_" gibi temizlenince çakışanlar)?
    /// Öyleyse sonucu arşivdeki sıra belirler ve paralel yazılamaz. "ad~1" biçimi başka bir dosyanın kısa adı olabilir.
    /// </summary>
    public static bool HasNameConflicts(IReadOnlyList<ArchiveEntry> entries, uint[]? indices, string destination)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in indices is null ? entries : indices.Select(i => entries[(int)i]))
        {
            if (entry.IsDirectory)
                continue;
            for (var tilde = entry.Path.IndexOf('~'); tilde >= 0; tilde = entry.Path.IndexOf('~', tilde + 1))
                if (tilde + 1 < entry.Path.Length && char.IsAsciiDigit(entry.Path[tilde + 1]))
                    return true;
            try
            {
                if (!seen.Add(SafePath.ResolveTarget(destination, entry.Path)))
                    return true;
            }
            catch (UnsafePathException)
            {
                // Zaten yazılmayacak.
            }
        }
        return false;
    }

    private static List<Chunk> SplitByFile(List<ArchiveEntry> entries, long total, int threads)
    {
        // İş parçacığı başına ~8 parça: sonda birinin uzun süre yalnız kalmaması için yeterince küçük.
        var target = Math.Clamp(total / (threads * 8L), MB, 64 * MB);
        var chunks = new List<Chunk>();
        var current = new Chunk();
        foreach (var entry in entries)
        {
            if (entry.Size >= target)
            {
                chunks.Add(new Chunk { Bytes = entry.Size, Indices = { (uint)entry.Index } });
                continue;
            }
            current.Indices.Add((uint)entry.Index);
            current.Bytes += entry.Size;
            if (current.Bytes >= target || current.Indices.Count >= MaxFilesPerChunk)
            {
                chunks.Add(current);
                current = new Chunk();
            }
        }
        if (current.Indices.Count > 0)
            chunks.Add(current);
        return chunks;
    }

    private static List<Chunk> SplitByBlock(List<ArchiveEntry> entries)
    {
        var blocks = new Dictionary<int, Chunk>();
        foreach (var entry in entries)
        {
            var key = entry.Block ?? -1; // klasörler ve boş dosyalar
            if (!blocks.TryGetValue(key, out var chunk))
                blocks[key] = chunk = new Chunk();
            chunk.Indices.Add((uint)entry.Index);
            chunk.Bytes += entry.Size;
        }
        return [.. blocks.Values];
    }

    /// <summary>7-Zip'in yöntem metninden ("BCJ2 LZMA2:26", "LZMA:1536m", "PPMD:o32:mem256m") açma belleği.</summary>
    internal static long DecoderMemory(string? method)
    {
        long memory = 32 * MB;
        foreach (var coder in (method ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = coder.Split(':');
            memory += parts[0].ToUpperInvariant() switch
            {
                "LZMA" or "LZMA2" when parts.Length > 1 => ParseSize(parts[1]) ?? 4096 * MB,
                "PPMD" => parts.Skip(1).Where(p => p.StartsWith("mem", StringComparison.Ordinal)).Select(p => ParseSize(p[3..])).FirstOrDefault() ?? 4096 * MB,
                "COPY" or "BCJ" or "BCJ2" or "ARM64" or "DELTA" or "DEFLATE" or "BZIP2" => 4 * MB,
                "ZSTD" or "BROTLI" => 160 * MB,
                _ => 64 * MB,
            };
        }
        return memory;
    }

    /// <summary>"26" → 2^26, "1536m" → 1536 MB, "192k" → 192 KB.</summary>
    private static long? ParseSize(string text)
    {
        if (text.Length == 0)
            return null;
        var shift = char.ToLowerInvariant(text[^1]) switch { 'b' => 0, 'k' => 10, 'm' => 20, 'g' => 30, _ => -1 };
        if (!long.TryParse(shift < 0 ? text : text[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            return null;
        if (shift < 0)
            return number <= 40 ? 1L << (int)number : null;
        return number <= long.MaxValue >> shift ? number << shift : null;
    }

    private sealed class Chunk
    {
        public List<uint> Indices { get; } = [];
        public long Bytes { get; set; }
    }
}
