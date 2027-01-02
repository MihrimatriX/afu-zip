using System.Text.RegularExpressions;
using AfuZip.Core;

namespace AfuZip.Engine.Zpaq;

/// <summary>
/// ZPAQ arşivi okuyucusu. Listeleme, tek girdi açma (-stdout), güvenli çıkarma (geçici alan + ExtractionSession)
/// ve bütünlük testi (t) destekler.
/// </summary>
internal sealed partial class ZpaqReader : IArchiveReader
{
    private readonly string _exePath;
    private readonly string? _password;

    public ZpaqReader(string exePath, string archivePath, string? password, IReadOnlyList<ArchiveEntry> entries)
    {
        _exePath = exePath;
        ArchivePath = Path.GetFullPath(archivePath);
        _password = password;
        Entries = entries;
    }

    public string ArchivePath { get; }
    public ArchiveFormat Format => ArchiveFormat.Zpaq;
    public string FormatName => "ZPAQ";
    public string EngineName => "zpaq";
    public IReadOnlyList<ArchiveEntry> Entries { get; }
    public bool IsSolid => true;

    public async Task<Stream> OpenEntryAsync(int index, CancellationToken ct = default)
    {
        var entry = Entries[index];
        if (entry.IsDirectory)
            throw new InvalidOperationException("Klasör girdisi stream olarak açılamaz.");

        if (ZpaqExecutable.IsZpaqFranz(_exePath))
        {
            var args = new List<string> { "x", ArchivePath, entry.Path, "-stdout" };
            AppendKey(args, _password);
            return await ZpaqExecutable.RunToMemoryAsync(_exePath, args, ct).ConfigureAwait(false);
        }

        // Klasik zpaq'ta -stdout yok: geçici klasöre çıkarıp belleğe al.
        var staging = Path.Combine(Path.GetTempPath(), "AfuZip", "zpaq-open", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var args = new List<string> { "x", ArchivePath, entry.Path, "-to", Path.Combine(staging, "entry.bin"), "-force" };
            AppendKey(args, _password);
            var res = await ZpaqExecutable.RunAsync(_exePath, args, ct: ct).ConfigureAwait(false);
            if (res.ExitCode != 0)
                throw new IOException($"ZPAQ girdisi açılamadı: {res.Combined.Trim()}");
            var bytes = await File.ReadAllBytesAsync(Path.Combine(staging, "entry.bin"), ct).ConfigureAwait(false);
            return new MemoryStream(bytes, writable: false);
        }
        finally
        {
            TryDeleteDir(staging);
        }
    }

    public async Task<ExtractionResult> ExtractAsync(
        IReadOnlyCollection<int>? indices,
        ExtractionOptions options,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken ct = default)
    {
        var session = new ExtractionSession(ArchivePath, options);
        var selected = indices is null
            ? Entries.ToList()
            : indices.Distinct().Order().Select(i => Entries[i]).ToList();

        var totalBytes = Math.Max(1, selected.Where(e => !e.IsDirectory).Sum(e => e.Size));
        var totalFiles = selected.Count(e => !e.IsDirectory);
        var staging = Path.Combine(Path.GetTempPath(), "AfuZip", "zpaq-extract", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);

        try
        {
            var args = new List<string> { "x", ArchivePath };
            if (indices is not null && selected.Count < Entries.Count && ZpaqExecutable.IsZpaqFranz(_exePath))
            {
                args.Add("-only");
                foreach (var item in selected)
                    args.Add(item.IsDirectory ? item.Path + "/" : item.Path);
            }
            args.AddRange(["-to", staging, "-force"]);
            if (ZpaqExecutable.IsZpaqFranz(_exePath))
                args.Add("-eng");
            AppendKey(args, _password);

            progress?.Report(new ArchiveProgress(0, totalBytes, Path.GetFileName(ArchivePath), 0, totalFiles));
            var result = await ZpaqExecutable.RunAsync(_exePath, args, onLine: line =>
            {
                if (TryParsePercent(line) is { } pct)
                    progress?.Report(new ArchiveProgress((long)(totalBytes * pct * 0.6), totalBytes, Path.GetFileName(ArchivePath), 0, totalFiles));
            }, ct: ct).ConfigureAwait(false);

            if (result.ExitCode != 0)
            {
                if (ZpaqExecutable.LooksLikePasswordError(result.Combined))
                    throw new ArchivePasswordException("ZPAQ parolası yanlış.", wasProvided: _password is not null);
                throw new IOException($"ZPAQ çıkarma başarısız (kod {result.ExitCode}): {FirstErrorLine(result.Combined)}");
            }

            long copiedBytes = 0;
            var doneFiles = 0;
            foreach (var entry in selected)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.IsDirectory)
                {
                    session.CreateDirectory(entry);
                    continue;
                }

                var stagedPath = ResolveStagedFile(staging, entry.Path);
                if (stagedPath is null || !File.Exists(stagedPath))
                {
                    session.FailFile(entry, null, "Arşivden çıkarılan dosya bulunamadı.");
                    continue;
                }

                var target = session.BeginFile(entry);
                if (target is null)
                    continue;

                try
                {
                    await using (var src = new FileStream(stagedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan))
                    await using (var dst = session.OpenOutput(target))
                        await src.CopyToAsync(dst, ct).ConfigureAwait(false);
                    session.CompleteFile(entry, target);
                    copiedBytes += entry.Size;
                    doneFiles++;
                    progress?.Report(new ArchiveProgress(
                        (long)(totalBytes * 0.6) + (long)(copiedBytes * 0.4),
                        totalBytes, entry.Path, doneFiles, totalFiles));
                }
                catch (ExtractionLimitExceededException)
                {
                    session.FailFile(entry, target, "Çıkarma boyutu güvenlik sınırını aştı.");
                    throw;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    session.FailFile(entry, target, ex.Message);
                }
            }

            progress?.Report(new ArchiveProgress(totalBytes, totalBytes, "", totalFiles, totalFiles));
            return session.Result;
        }
        finally
        {
            TryDeleteDir(staging);
        }
    }

    public async Task<TestResult> TestAsync(
        IReadOnlyCollection<int>? indices = null,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken ct = default)
    {
        var files = Entries.Where(e => !e.IsDirectory).ToList();
        var totalBytes = Math.Max(1, files.Sum(e => e.Size));
        progress?.Report(new ArchiveProgress(0, totalBytes, Path.GetFileName(ArchivePath), 0, files.Count));

        var args = new List<string> { "t", ArchivePath };
        if (ZpaqExecutable.IsZpaqFranz(_exePath))
            args.Add("-eng");
        AppendKey(args, _password);

        var run = await ZpaqExecutable.RunAsync(_exePath, args, onLine: line =>
        {
            if (TryParsePercent(line) is { } pct)
                progress?.Report(new ArchiveProgress((long)(totalBytes * pct), totalBytes, Path.GetFileName(ArchivePath), 0, files.Count));
        }, ct: ct).ConfigureAwait(false);

        if (run.ExitCode != 0 && ZpaqExecutable.LooksLikePasswordError(run.Combined))
            throw new ArchivePasswordException("ZPAQ parolası yanlış.", wasProvided: _password is not null);

        progress?.Report(new ArchiveProgress(totalBytes, totalBytes, "", files.Count, files.Count));
        var outcome = new TestResult();
        if (run.ExitCode == 0)
        {
            for (var i = 0; i < files.Count; i++)
                outcome.AddTested();
            return outcome;
        }

        outcome.AddFailed(Path.GetFileName(ArchivePath), FirstErrorLine(run.Combined));
        return outcome;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string? ResolveStagedFile(string stagingRoot, string entryPath)
    {
        var rel = entryPath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(stagingRoot, rel));
        var root = Path.GetFullPath(stagingRoot);
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return null;
        return full;
    }

    internal static void AppendKey(List<string> args, string? password)
    {
        if (!string.IsNullOrEmpty(password))
        {
            args.Add("-key");
            args.Add(password);
        }
    }

    [GeneratedRegex(@"(?<pct>\d{1,3}(?:[.,]\d+)?)\s*%")]
    private static partial Regex PercentRegex();

    internal static double? TryParsePercent(string line)
    {
        var m = PercentRegex().Match(line);
        if (!m.Success)
            return null;
        var text = m.Groups["pct"].Value.Replace(',', '.');
        return double.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var pct) && pct is >= 0 and <= 100
            ? pct / 100.0
            : null;
    }

    internal static string FirstErrorLine(string output)
    {
        foreach (var raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("fail", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("corrupt", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("!", StringComparison.Ordinal))
                return line;
        }
        return output.Trim().Split('\n').LastOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? "ZPAQ işlemi başarısız.";
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
