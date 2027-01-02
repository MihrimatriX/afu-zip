using System.Globalization;
using System.Text.RegularExpressions;
using AfuZip.Core;

namespace AfuZip.Engine.Zpaq;

/// <summary>
/// zpaqfranz l ve zpaq l çıktısını <see cref="ArchiveEntry"/> listesine çevirir.
/// </summary>
public static partial class ZpaqListParser
{
    // zpaqfranz: "2027-01-02 06:52:22 [  120.037   dir # src/"
    //            "2027-01-02 06:52:22    120.000    1% + src/buyuk.bin"
    //            "2027-01-02 06:52:22         29 >999% + src/çiçek.txt"
    [GeneratedRegex(@"^(?<date>\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2})\s+(?<rest>.+)$")]
    private static partial Regex FranzLineRegex();

    [GeneratedRegex(@"^\[\s*(?<size>[\d.,]+)\s+dir\s+(?<flag>[#+-])\s+(?<path>.+)$")]
    private static partial Regex FranzDirRegex();

    [GeneratedRegex(@"^(?<size>[\d.,]+)\s+(?<ratio>[<>]?\d+%|\s*-)\s+(?<flag>[#+-])\s+(?<path>.+)$")]
    private static partial Regex FranzFileRegex();

    // klasik zpaq 7.15: "- 2027-01-02 06:52:22        120000 000000 src/buyuk.bin"
    [GeneratedRegex(@"^(?<flag>[-+?])\s+(?<date>\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2})\s+(?<size>[\d.,]+)\s+\S+\s+(?<path>.+)$")]
    private static partial Regex ClassicZpaqRegex();

    public static IReadOnlyList<ArchiveEntry> Parse(string output, bool isEncrypted)
    {
        var entries = new List<ArchiveEntry>();
        var inTable = false;
        var seenSeparator = false;

        using var reader = new StringReader(output);
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.TrimEnd('\r');
            if (!inTable)
            {
                if (line.StartsWith("---------- ", StringComparison.Ordinal))
                {
                    inTable = true;
                    seenSeparator = true;
                    continue;
                }

                // Klasik zpaq 7.15 başlık çizgisi olmadan doğrudan "- yyyy-MM-dd ..." satırları basar.
                if (TryParseClassic(line, entries.Count, isEncrypted) is { } classic)
                {
                    entries.Add(classic);
                    continue;
                }
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                if (seenSeparator)
                    break;
                continue;
            }

            if (TryParseFranz(line, entries.Count, isEncrypted) is { } entry)
                entries.Add(entry);
        }

        return entries;
    }

    private static ArchiveEntry? TryParseFranz(string line, int index, bool isEncrypted)
    {
        var match = FranzLineRegex().Match(line);
        if (!match.Success)
            return null;

        DateTimeOffset? modified = DateTime.TryParseExact(
            match.Groups["date"].Value,
            "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dt)
            ? new DateTimeOffset(dt, TimeSpan.Zero)
            : null;

        var rest = match.Groups["rest"].Value.TrimStart();

        var dirMatch = FranzDirRegex().Match(rest);
        if (dirMatch.Success)
        {
            if (dirMatch.Groups["flag"].Value == "-")
                return null; // silinmiş sürüm kaydı
            var path = NormalizePath(dirMatch.Groups["path"].Value);
            if (path.Length == 0)
                return null;
            return new ArchiveEntry(index, path, IsDirectory: true, Size: 0, PackedSize: null,
                Modified: modified, IsEncrypted: isEncrypted, IsSymlink: false, Method: "ZPAQ", Crc: null);
        }

        var fileMatch = FranzFileRegex().Match(rest);
        if (fileMatch.Success)
        {
            if (fileMatch.Groups["flag"].Value == "-")
                return null;
            var path = NormalizePath(fileMatch.Groups["path"].Value);
            if (path.Length == 0)
                return null;
            var size = ParseGroupedLong(fileMatch.Groups["size"].Value);
            return new ArchiveEntry(index, path, IsDirectory: false, Size: size, PackedSize: null,
                Modified: modified, IsEncrypted: isEncrypted, IsSymlink: false, Method: "ZPAQ", Crc: null);
        }

        return null;
    }

    private static ArchiveEntry? TryParseClassic(string line, int index, bool isEncrypted)
    {
        var match = ClassicZpaqRegex().Match(line.TrimStart());
        if (!match.Success)
            return null;

        var path = NormalizePath(match.Groups["path"].Value);
        if (path.Length == 0)
            return null;

        DateTimeOffset? modified = DateTime.TryParseExact(
            match.Groups["date"].Value,
            "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dt)
            ? new DateTimeOffset(dt, TimeSpan.Zero)
            : null;

        var isDir = match.Groups["path"].Value.EndsWith('/') || match.Groups["path"].Value.EndsWith('\\');
        var size = isDir ? 0 : ParseGroupedLong(match.Groups["size"].Value);
        return new ArchiveEntry(index, path, isDir, size, PackedSize: null, Modified: modified,
            Crc: null, Method: "ZPAQ", IsEncrypted: isEncrypted, IsSymlink: false);
    }

    private static long ParseGroupedLong(string text)
    {
        Span<char> digits = stackalloc char[text.Length];
        var len = 0;
        foreach (var ch in text)
        {
            if (char.IsAsciiDigit(ch))
                digits[len++] = ch;
        }
        return long.TryParse(digits[..len], CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static string NormalizePath(string path) =>
        path.Replace('\\', '/').Trim().TrimEnd('/');
}
