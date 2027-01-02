using AfuZip.Core;

namespace AfuZip.Engine.Zpaq;

/// <summary>
/// ZPAQ arşivi motoru (zpaqfranz / zpaq). PAQ bağlam karıştırma, BWT, LZ77, blok düzeyinde tekilleştirme (deduplication)
/// ve AES-256 şifreleme desteğiyle yüksek oranlı .zpaq arşivleri oluşturur, açar, çıkarır ve test eder.
/// </summary>
public sealed class ZpaqEngine : IArchiveEngine
{
    private readonly Lazy<string?> _executable;

    public ZpaqEngine(string? executablePath = null)
    {
        _executable = new(() => ZpaqExecutable.TryFind(executablePath));
    }

    public string Name => "zpaq";

    public bool IsAvailable => _executable.Value is not null;

    public string? ExecutablePath => _executable.Value;

    public bool Supports(ArchiveFormat format, Capability needed) =>
        IsAvailable &&
        format == ArchiveFormat.Zpaq &&
        !needed.HasFlag(Capability.Update);

    public async Task<IArchiveReader> OpenAsync(string archivePath, OpenOptions options, CancellationToken ct = default)
    {
        var exe = RequireExecutable();
        var fullPath = Path.GetFullPath(archivePath);
        string? password = null;
        var encrypted = false;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var args = new List<string> { "l", fullPath };
            if (ZpaqExecutable.IsZpaqFranz(exe))
                args.Add("-eng");
            ZpaqReader.AppendKey(args, password);

            var res = await ZpaqExecutable.RunAsync(exe, args, ct: ct).ConfigureAwait(false);
            if (res.ExitCode == 0)
            {
                var entries = ZpaqListParser.Parse(res.StdOut, encrypted);
                return new ZpaqReader(exe, fullPath, password, entries);
            }

            if (ZpaqExecutable.LooksLikePasswordError(res.Combined))
            {
                encrypted = true;
                if (password is not null)
                {
                    options.Passwords?.OnPasswordRejected(fullPath);
                    throw new ArchivePasswordException("ZPAQ parolası yanlış.", wasProvided: true);
                }

                if (options.Passwords is null)
                    throw new ArchivePasswordException("ZPAQ arşivi şifreli; parola gerekli.", wasProvided: false);

                var next = await options.Passwords.GetPasswordAsync(fullPath, ct).ConfigureAwait(false);
                if (next is null)
                    throw new ArchivePasswordException("Parola girilmedi.", wasProvided: false);
                password = next;
                continue;
            }

            throw new InvalidDataException($"ZPAQ arşivi açılamadı: {ZpaqReader.FirstErrorLine(res.Combined)}");
        }

        throw new ArchivePasswordException("ZPAQ parolası yanlış.", wasProvided: password is not null);
    }

    public async Task CreateAsync(CreateRequest request, IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default)
    {
        var exe = RequireExecutable();
        var sources = SourceCollector.Collect(request.Sources);
        if (sources.Count == 0)
            throw new ArgumentException("Sıkıştırılacak dosya yok.");

        var totalBytes = Math.Max(1, sources.Sum(s => s.Size));
        var totalFiles = sources.Count(s => !s.IsDirectory);
        var level = Math.Clamp(request.Preset.Level, 0, 5);
        var tuning = CompressionTuner.Tune(request.Preset, CompressionInput.Of(sources), SystemResources.Current(),
            request.Threads, request.MemoryLimit);

        // Farklı klasörlerden gelen kaynakları üst klasörüne göre gruplayarak göreli yolları koru.
        var groups = request.Sources
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
            .GroupBy(p => Path.GetDirectoryName(p) ?? p,
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToList();

        var finalPath = Path.GetFullPath(request.ArchivePath);
        var targetDir = Path.GetDirectoryName(finalPath)!;
        Directory.CreateDirectory(targetDir);
        // zpaq/zpaqfranz .zpaq ile bitmeyen ada kendiliğinden .zpaq ekler; geçici ad .zpaq ile bitmeli.
        var tempZpaq = Path.Combine(targetDir, $".afuzip-{Guid.NewGuid():N}.tmp.zpaq");

        try
        {
            var groupIndex = 0;
            foreach (var group in groups)
            {
                ct.ThrowIfCancellationRequested();
                var workDir = group.Key;
                var relItems = group.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Cast<string>().ToList();
                if (relItems.Count == 0)
                    continue;

                var args = new List<string> { "a", tempZpaq };
                args.AddRange(relItems);
                args.Add($"-m{level}");
                args.Add($"-t{tuning.Threads}");
                args.Add("-noattributes");
                if (ZpaqExecutable.IsZpaqFranz(exe))
                    args.Add("-eng");
                ZpaqReader.AppendKey(args, request.Password);

                var baseFraction = (double)groupIndex / groups.Count;
                var slice = 1.0 / groups.Count;
                progress?.Report(new ArchiveProgress((long)(totalBytes * baseFraction), totalBytes, relItems[0], 0, totalFiles));

                var run = await ZpaqExecutable.RunAsync(exe, args, workingDirectory: workDir, onLine: line =>
                {
                    if (ZpaqReader.TryParsePercent(line) is { } pct)
                        progress?.Report(new ArchiveProgress((long)(totalBytes * (baseFraction + pct * slice)), totalBytes, relItems[0], 0, totalFiles));
                }, ct: ct).ConfigureAwait(false);

                if (run.ExitCode != 0)
                    throw new IOException($"ZPAQ arşivi oluşturulamadı (kod {run.ExitCode}): {ZpaqReader.FirstErrorLine(run.Combined)}");

                groupIndex++;
            }

            if (!File.Exists(tempZpaq))
                throw new IOException("ZPAQ motoru çıktı dosyasını oluşturmadı.");

            if (request.VolumeSize is { } volumeSize)
            {
                using var target = new OutputTarget(finalPath, volumeSize);
                await using (var src = new FileStream(tempZpaq, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan))
                    await src.CopyToAsync(target.Stream, ct).ConfigureAwait(false);
                target.Commit();
            }
            else if (File.Exists(finalPath))
            {
                try
                {
                    File.Replace(tempZpaq, finalPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
                {
                    File.Move(tempZpaq, finalPath, overwrite: true);
                }
            }
            else
            {
                File.Move(tempZpaq, finalPath);
            }

            progress?.Report(new ArchiveProgress(totalBytes, totalBytes, "", totalFiles, totalFiles));
        }
        finally
        {
            try
            {
                if (File.Exists(tempZpaq))
                    File.Delete(tempZpaq);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private string RequireExecutable() =>
        _executable.Value ?? throw new NotSupportedException("ZPAQ motoru (zpaqfranz) bulunamadı.");
}
