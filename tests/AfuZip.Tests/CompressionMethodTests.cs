namespace AfuZip.Tests;

/// <summary>Kullanıcıya sunulan yöntemler: biçime göre liste, ayar aralıkları, uyumluluk uyarıları ve tahmine yansımaları.</summary>
public class CompressionMethodTests
{
    private const long MB = 1L << 20, GB = 1L << 30;

    private static readonly SystemResources Workstation = new(24, 64 * GB, 40 * GB);

    private static bool Everything(ArchiveFormat format, string method) => true;

    /// <summary>Ek motor (7z-zs.dll) olmadan.</summary>
    private static bool OfficialOnly(ArchiveFormat format, string method) =>
        method is not ("ZSTD" or "FLZMA2" or "BROTLI" or "LZ4" or "LZ5" or "LIZARD");

    [Fact]
    public void Lists_StartWithTheDefault_AndFollowTheEngines()
    {
        Assert.Equal("FLZMA2", CompressionMethods.For(ArchiveFormat.SevenZip, Everything)[0].Id);
        Assert.Equal("LZMA2", CompressionMethods.For(ArchiveFormat.SevenZip, OfficialOnly)[0].Id);
        Assert.Equal("Deflate", CompressionMethods.For(ArchiveFormat.Zip, Everything)[0].Id);
        Assert.Empty(CompressionMethods.For(ArchiveFormat.Zstd, OfficialOnly));

        // Tek akışlı biçimlerin, tar'ın ve zpaq'ın tek yöntemi vardır.
        foreach (var format in new[] { ArchiveFormat.GZip, ArchiveFormat.Xz, ArchiveFormat.BZip2, ArchiveFormat.Zstd,
                     ArchiveFormat.Lz4, ArchiveFormat.Lz5, ArchiveFormat.Lizard, ArchiveFormat.Brotli, ArchiveFormat.Tar, ArchiveFormat.Zpaq })
            Assert.Single(CompressionMethods.For(format, Everything));

        // zip'in tanımlamadığı yöntemler listede görünmez.
        var zip = CompressionMethods.For(ArchiveFormat.Zip, Everything).Select(m => m.Id).ToList();
        Assert.DoesNotContain("BROTLI", zip);
        Assert.DoesNotContain("LZ4", zip);
        Assert.DoesNotContain("FLZMA2", zip);
    }

    [Fact]
    public void EveryPreset_UsesAListedMethodAndAValidLevel()
    {
        foreach (var preset in CompressionPreset.All)
        {
            var method = CompressionMethods.Find(preset.Method);
            Assert.NotNull(method);
            Assert.Contains(method, CompressionMethods.For(preset.Format, Everything));
            Assert.InRange(preset.Level, method.MinLevel, method.MaxLevel);
            if (preset.Dictionary is { } dictionary)
                Assert.InRange(dictionary, 1, CompressionTuner.MaxDictionary(method.Id));
            if (preset.WordSize is { } word)
                Assert.InRange(word, method.WordRange!.Value.Min, method.WordRange.Value.Max);
        }
    }

    [Fact]
    public void DefaultLevels_AreInRange()
    {
        Assert.All(CompressionMethods.All, m => Assert.InRange(m.DefaultLevel, m.MinLevel, m.MaxLevel));
        Assert.Same(CompressionMethods.Find("Copy"), CompressionMethods.Find("store"));
        Assert.Null(CompressionMethods.Find("rar"));
    }

    [Theory]
    [InlineData(ArchiveFormat.SevenZip, "ZSTD", true)]
    [InlineData(ArchiveFormat.SevenZip, "BROTLI", true)]
    [InlineData(ArchiveFormat.SevenZip, "LZ4", true)]
    [InlineData(ArchiveFormat.SevenZip, "FLZMA2", false)]
    [InlineData(ArchiveFormat.SevenZip, "LZMA2", false)]
    [InlineData(ArchiveFormat.Zip, "ZSTD", true)]
    [InlineData(ArchiveFormat.Zip, "Deflate", false)]
    [InlineData(ArchiveFormat.Zip, "Copy", false)]
    [InlineData(ArchiveFormat.Zstd, "ZSTD", false)]
    public void CompatibilityNote_WarnsOnlyWhenOthersMayNotOpenIt(ArchiveFormat format, string method, bool warns) =>
        Assert.Equal(warns, CompressionMethods.CompatibilityNote(format, method) is not null);

    [Fact]
    public void Estimate_ReportsTheTuningItWillUse_AndHonoursLimits()
    {
        SourceItem[] sources = [new(@"C:\p\a.dll", "a.dll", false, 2 * GB), new(@"C:\p\b.dll", "b.dll", false, 2 * GB)];

        var free = CompressionEstimator.Estimate(sources, CompressionPreset.Maximum, system: Workstation);
        Assert.Equal(24, free.Tuning.Threads);
        Assert.InRange(free.Tuning.EstimatedMemory, 1, Workstation.CompressionBudget);

        var limited = CompressionEstimator.Estimate(sources, CompressionPreset.Maximum, threads: 4, memoryLimit: 2 * GB, system: Workstation);
        Assert.InRange(limited.Tuning.Threads, 1, 4);
        Assert.True(limited.Tuning.EstimatedMemory <= 2 * GB, $"{limited.Tuning.EstimatedMemory / MB} MB");
        Assert.True(limited.Tuning.Dictionary < free.Tuning.Dictionary);
        Assert.True(limited.EstimatedTime > free.EstimatedTime);
    }
}
