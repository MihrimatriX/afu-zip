namespace AfuZip.Core;

public sealed record ExtractionIssue(string EntryPath, string Reason);

/// <summary>Sayaçlar birden çok iş parçacığından artırılabilir; listeler iş bitince okunur.</summary>
public sealed class ExtractionResult
{
    private readonly Lock _lock = new();
    private readonly List<ExtractionIssue> _blocked = [];
    private readonly List<ExtractionIssue> _failed = [];
    private int _extracted, _directories, _skipped;
    private long _bytesWritten;

    public int Extracted => _extracted;
    public int Directories => _directories;
    public int Skipped => _skipped;
    public long BytesWritten => Interlocked.Read(ref _bytesWritten);

    /// <summary>Güvenlik nedeniyle yazılmayan girdiler (yol aşımı, symlink...).</summary>
    public IReadOnlyList<ExtractionIssue> Blocked => _blocked;

    /// <summary>Okuma veya yazma hatası alan girdiler (CRC, yanlış parola...).</summary>
    public IReadOnlyList<ExtractionIssue> Failed => _failed;

    public bool Success => _failed.Count == 0;

    internal void AddExtracted() => Interlocked.Increment(ref _extracted);
    internal void AddDirectory() => Interlocked.Increment(ref _directories);
    internal void AddSkipped() => Interlocked.Increment(ref _skipped);
    internal long AddBytes(int count) => Interlocked.Add(ref _bytesWritten, count);
    internal void AddBlocked(string path, string reason)
    {
        lock (_lock)
            _blocked.Add(new(path, reason));
    }

    internal void AddFailed(string path, string reason)
    {
        lock (_lock)
            _failed.Add(new(path, reason));
    }

    /// <summary>"312 dosya çıkarıldı."; atlanan, engellenen ve hatalı dosyalar yalnızca varsa yazılır.</summary>
    public override string ToString() => string.Join(", ", new[]
    {
        Extracted == 0 && Directories > 0 ? $"{Directories:N0} klasör çıkarıldı" : $"{Extracted:N0} dosya çıkarıldı",
        Skipped > 0 ? $"{Skipped:N0} dosya atlandı" : null,
        Blocked.Count > 0 ? $"{Blocked.Count:N0} dosya güvenlik için engellendi" : null,
        Failed.Count > 0 ? $"{Failed.Count:N0} dosya çıkarılamadı" : null,
    }.Where(s => s is not null)) + ".";
}

public sealed class UnsafePathException(string entryPath, string reason)
    : IOException($"Güvensiz yol engellendi: '{entryPath}' ({reason})")
{
    public string EntryPath { get; } = entryPath;
    public string Reason { get; } = reason;
}

public sealed class ExtractionLimitExceededException(string message) : IOException(message);

public sealed class ArchivePasswordException(string archivePath, bool wasProvided)
    : IOException(wasProvided ? $"Parola yanlış: {Path.GetFileName(archivePath)}" : $"Bu arşiv parola istiyor: {Path.GetFileName(archivePath)}")
{
    public bool WasProvided { get; } = wasProvided;
}
