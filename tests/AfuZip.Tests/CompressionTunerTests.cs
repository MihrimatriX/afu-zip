namespace AfuZip.Tests;

/// <summary>Ayarların donanıma uyarlanması: bellek sınırı aşılmaz, sözlük veriden büyük olmaz, çekirdekler boş kalmaz.</summary>
public class CompressionTunerTests
{
    private const long MB = 1L << 20, GB = 1L << 30;

    /// <summary>24 iş parçacığı, 64 GB bellek (40 GB boş).</summary>
    private static readonly SystemResources Workstation = new(24, 64 * GB, 40 * GB);

    private static readonly SystemResources Laptop = new(8, 8 * GB, 3 * GB);

    private static CompressionPreset SevenZip(string method, int level) =>
        new("test", method, ArchiveFormat.SevenZip, method, level, Solid: true, "test");

    private static CompressionPreset Zip(string method, int level) =>
        new("test", method, ArchiveFormat.Zip, method, level, Solid: false, "test");

    public static TheoryData<string, bool, int> EveryMethod()
    {
        var data = new TheoryData<string, bool, int>();
        foreach (var level in new[] { 1, 5, 9 })
        {
            foreach (var method in new[] { "LZMA2", "FLZMA2", "LZMA", "PPMd", "BZip2", "ZSTD", "BROTLI", "LZ4" })
                data.Add(method, false, level);
            foreach (var method in new[] { "Deflate", "BZip2", "LZMA", "PPMd", "ZSTD" })
                data.Add(method, true, level);
        }
        data.Add("ZSTD", false, 22);
        data.Add("ZSTD", true, 22);
        data.Add("BROTLI", false, 11);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryMethod))]
    public void StaysWithinMemory_AndUsesAtLeastOneThread(string method, bool zip, int level)
    {
        var preset = zip ? Zip(method, level) : SevenZip(method, level);
        foreach (var machine in new[] { Workstation, Laptop })
            foreach (var input in new CompressionInput[] { new(0, 1, 0), new(5 * MB, 100, MB), new(3 * GB, 1000, 100 * MB), new(200 * GB, 3, 150 * GB) })
            {
                var tuning = CompressionTuner.Tune(preset, input, machine);
                Assert.InRange(tuning.Threads, 1, machine.Threads);
                // Tek iş parçacığının zorunlu belleği küçük makinede bütçeyi aşabilir (zstd 22: ~2 GB); üstüne çıkılmaz.
                if (tuning.Threads * (tuning.ThreadsPerFile ?? 1) > 1)
                    Assert.True(tuning.EstimatedMemory <= machine.CompressionBudget,
                        $"{method} {level}, {machine.Threads} iş parçacığı, {input}: {tuning.EstimatedMemory / MB} MB > {machine.CompressionBudget / MB} MB");
            }
    }

    [Fact]
    public void Budget_LeavesRoomForOtherPrograms()
    {
        Assert.Equal(38 * GB, Workstation.CompressionBudget);
        Assert.True(Laptop.CompressionBudget < Laptop.AvailableMemory);
        // Bellek doluyken bile iş yapılabilsin.
        Assert.Equal(GB, new SystemResources(8, 8 * GB, 0).CompressionBudget);
    }

    [Fact]
    public void MaximumPreset_DictionaryFollowsDataThenMemory()
    {
        CompressionTuning Tune(long input, SystemResources machine) =>
            CompressionTuner.Tune(CompressionPreset.Maximum, new(input, 10, input / 2), machine);

        Assert.Equal(GB, Tune(20 * GB, Workstation).Dictionary);
        Assert.Equal(512 * MB, Tune(500 * MB, Workstation).Dictionary);
        Assert.Equal(24, Tune(20 * GB, Workstation).Threads);
        // 2,5 GB bütçe: 1 GB sözlük 7 GB isterdi.
        Assert.InRange(Tune(20 * GB, Laptop).Dictionary!.Value, 192 * MB, 384 * MB);
    }

    [Fact]
    public void ArchivePreset_UsesLargeDictionary()
    {
        var tuning = CompressionTuner.Tune(CompressionPreset.Archive, new(20 * GB, 10, GB), Workstation);
        Assert.Equal(2 * GB, tuning.Dictionary);
        Assert.Null(tuning.BlockSize); // oran önce gelir: parçalar küçültülmez
        Assert.InRange(tuning.DecoderMemory, 2 * GB, 3 * GB);
    }

    [Fact]
    public void Lzma2_SplitsSmallJobsSoEveryCoreWorks()
    {
        // Eskiden 240 MB seviye 5'te iki parça olur, 24 iş parçacığının dördü çalışırdı.
        var tuning = CompressionTuner.Tune(SevenZip("LZMA2", 5), new(240 * MB, 100, 10 * MB), Workstation);
        Assert.Equal(32 * MB, tuning.Dictionary);
        Assert.Equal(32 * MB, tuning.BlockSize);
        Assert.Equal(16, tuning.Threads);

        // Büyük işte 7-Zip'in kendi parçası (sözlüğün 4 katı) bütün çekirdeklere yeter.
        Assert.Null(CompressionTuner.Tune(SevenZip("LZMA2", 5), new(20 * GB, 100, GB), Workstation).BlockSize);
        // xz'de parça boyu verilemez; sözlük küçülür ama xz -6'nınkinin (8 MB) altına inmez.
        var xz = new CompressionPreset("xz", "xz", ArchiveFormat.Xz, "LZMA2", 6, false, "");
        Assert.Equal(8 * MB, CompressionTuner.Tune(xz, CompressionInput.Single(200 * MB), Workstation).Dictionary);
        Assert.Equal(64 * MB, CompressionTuner.Tune(xz, CompressionInput.Single(20 * GB), Workstation).Dictionary);
    }

    [Fact]
    public void ZstdInZip_SharesCoresByFileSize()
    {
        // Çok sayıda küçük dosya yan yana...
        var small = CompressionTuner.Tune(Zip("ZSTD", 3), new(GB, 5000, 10 * MB), Workstation);
        Assert.Equal((24, 1), (small.Threads, small.ThreadsPerFile));
        // ...tek büyük dosya bütün çekirdeklerle.
        var single = CompressionTuner.Tune(Zip("ZSTD", 3), CompressionInput.Single(GB), Workstation);
        Assert.Equal((1, 24), (single.Threads, single.ThreadsPerFile));
        var half = CompressionTuner.Tune(Zip("ZSTD", 3), new(2 * GB, 100, GB), Workstation);
        Assert.Equal((2, 12), (half.Threads, half.ThreadsPerFile));
    }

    [Fact]
    public void ExplicitLimits_AreRespected()
    {
        var tuning = CompressionTuner.Tune(CompressionPreset.Maximum, new(20 * GB, 10, GB), Workstation, threads: 6, memoryLimit: 2 * GB);
        Assert.Equal(6, tuning.Threads);
        Assert.Equal(2 * GB, tuning.MemoryLimit);
        Assert.True(tuning.EstimatedMemory <= 2 * GB);
    }

    [Fact]
    public void Properties_CarryTheTuning()
    {
        var tuning = CompressionTuner.Tune(CompressionPreset.Maximum, new(20 * GB, 10, GB), Workstation);
        var props = AfuZip.Engine.SevenZip.SevenZipProperties.For("7z", CompressionPreset.Maximum, false, false, null, tuning);
        Assert.Contains(("0", "FLZMA2"), props);
        Assert.Contains(("0d", $"{GB}b"), props); // "b": bayt; eksiz sayıyı 7-Zip 2'nin üssü sanır
        Assert.Contains(("0fb", "273"), props);
        Assert.Contains(("mt", "24"), props);

        var zip = Zip("ZSTD", 3);
        Assert.Contains(("m", "ZSTD:mt1"), AfuZip.Engine.SevenZip.SevenZipProperties.For("zip", zip, false, false, null,
            CompressionTuner.Tune(zip, new(GB, 5000, 10 * MB), Workstation)));
    }

    [Fact]
    public void CurrentMachine_ReportsPlausibleValues()
    {
        var current = SystemResources.Current();
        Assert.Equal(Environment.ProcessorCount, current.Threads);
        Assert.InRange(current.AvailableMemory, 1, current.TotalMemory);
        Assert.InRange(current.CompressionBudget, 1, current.TotalMemory);
    }
}
