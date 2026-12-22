namespace AfuZip.Core;

/// <summary>"Test et": girdiler diske yazılmadan açılır ve CRC/bütünlük doğrulanır.</summary>
public sealed class TestResult
{
    private readonly Lock _lock = new();
    private readonly List<ExtractionIssue> _failed = [];
    private int _tested;

    public int Tested => _tested;
    public IReadOnlyList<ExtractionIssue> Failed => _failed;
    public bool Success => _failed.Count == 0;

    public void AddTested() => Interlocked.Increment(ref _tested);

    public void AddFailed(string entryPath, string reason)
    {
        lock (_lock)
            _failed.Add(new(entryPath, reason));
    }

    public override string ToString() => Success
        ? $"Arşiv sağlam: {Tested:N0} dosya denetlendi."
        : $"{_failed.Count:N0} dosya bozuk, {Tested:N0} dosya sağlam.";
}
