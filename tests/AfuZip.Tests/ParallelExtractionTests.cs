using System.IO.Compression;
using AfuZip.Engine.SevenZip;

namespace AfuZip.Tests;

/// <summary>Zip ve çok bloklu 7z çok çekirdekle açılır; sonuç sıralı çıkarmayla birebir aynı olmalı.</summary>
public class ParallelExtractionTests
{
    private static readonly SevenZipEngine Engine = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static void RequireSevenZip()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "7z.dll yalnızca Windows'ta yüklenir.");
        Assert.SkipUnless(Engine.IsAvailable, "7z.dll bulunamadı (tools/fetch-engine.ps1).");
    }

    private static ArchiveEntry File_(int index, string path, long size = 1 << 20, bool encrypted = false, int? block = null, string method = "Deflate") =>
        new(index, path, false, size, size, null, null, method, encrypted, false, block);

    /// <summary>Paralel yola girecek kadar büyük, değişik boylarda dosyalar.</summary>
    private static string BuildSource(TempDir temp)
    {
        for (var i = 0; i < 300; i++)
            temp.WriteFile($"kaynak/k{i % 7}/dosya{i}.txt", string.Concat(Enumerable.Repeat($"satır {i} çğış\n", i * 3)));
        temp.WriteFile("kaynak/büyük.bin", ManagedEngineTests.RandomBytes(9_000_000));
        temp.WriteFile("kaynak/boş.txt", "");
        return temp["kaynak"];
    }

    [Theory]
    [InlineData(".zip", "Deflate", false)]
    [InlineData(".zip", "ZSTD", false)]
    [InlineData(".7z", "LZMA2", false)]
    [InlineData(".7z", "ZSTD", true)]
    public async Task ManyFiles_ExtractIdentically_WithCompleteProgress(string extension, string method, bool solid)
    {
        RequireSevenZip();
        Assert.SkipUnless(Engine.CanWrite(extension == ".zip" ? ArchiveFormat.Zip : ArchiveFormat.SevenZip, method), $"{method} yazılamıyor.");
        using var temp = new TempDir();
        var source = BuildSource(temp);
        var archive = temp["test" + extension];
        await Engine.CreateAsync(new CreateRequest(archive, [source],
            new CompressionPreset("t", method, extension == ".zip" ? ArchiveFormat.Zip : ArchiveFormat.SevenZip, method, 1, solid, "")), ct: Ct);

        await using var reader = await Engine.OpenAsync(archive, OpenOptions.Default, Ct);
        if (!solid)
            Assert.NotNull(ExtractionPlan.Create(reader.Format, reader.Entries, null, 8, 8L << 30));

        var reports = new List<ArchiveProgress>();
        var result = await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]), new Collector(reports), Ct);
        Assert.True(result.Success, string.Join("; ", result.Failed));
        Assert.Equal(302, result.Extracted);
        Assert.Equal(TempDir.Hashes(source), TempDir.Hashes(temp["çıkan/kaynak"]));
        Assert.Equal(new DirectoryInfo(source).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length), result.BytesWritten);
        // İlerleme geri gitmez ve sona varır.
        Assert.Equal(reports.Select(r => r.CompletedBytes).Order(), reports.Select(r => r.CompletedBytes));
        Assert.InRange(reports[^1].Fraction!.Value, 0.95, 1);

        var test = await reader.TestAsync(ct: Ct);
        Assert.True(test.Success);
        Assert.Equal(302, test.Tested);

        // Seçilen girdiler: başkası yazılmaz.
        var some = reader.Entries.Where(e => !e.IsDirectory && e.Path.Contains("/k3/")).Select(e => e.Index).ToList();
        var partial = await reader.ExtractAsync(some, new ExtractionOptions(temp["kısmi"]), ct: Ct);
        Assert.Equal(some.Count, partial.Extracted);
        Assert.Equal(some.Count, Directory.GetFiles(temp["kısmi"], "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task ExistingFiles_AreRenamedWithoutCollidingWithRealNames()
    {
        RequireSevenZip();
        using var temp = new TempDir();
        // "a (2).txt" hem yeniden adlandırılan a.txt'nin adayı hem gerçek bir dosya.
        for (var i = 0; i < 150; i++)
        {
            temp.WriteFile($"kaynak/{i}.txt", $"ilk {i}");
            temp.WriteFile($"kaynak/{i} (2).txt", $"ikinci {i}");
            temp.WriteFile($"çıkan/kaynak/{i}.txt", $"eski {i}");
        }
        var archive = temp["test.zip"];
        await Engine.CreateAsync(new CreateRequest(archive, [temp["kaynak"]], CompressionPreset.Share), ct: Ct);

        await using var reader = await Engine.OpenAsync(archive, OpenOptions.Default, Ct);
        var result = await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]) { Overwrite = OverwritePolicy.Rename }, ct: Ct);
        Assert.True(result.Success, string.Join("; ", result.Failed));

        var contents = Directory.GetFiles(temp["çıkan/kaynak"]).Select(File.ReadAllText).ToHashSet();
        Assert.Equal(450, contents.Count); // hiçbir içerik öbürünün üzerine yazılmadı
        for (var i = 0; i < 150; i++)
            Assert.Subset(contents, new HashSet<string> { $"ilk {i}", $"ikinci {i}", $"eski {i}" });
    }

    [Fact]
    public async Task CorruptEntry_FailsAlone_AndLeavesNoPartialFile()
    {
        RequireSevenZip();
        using var temp = new TempDir();
        var source = BuildSource(temp);
        temp.WriteFile("kaynak/hedef.txt", new string('Q', 3000));
        var archive = temp["test.zip"];
        await Engine.CreateAsync(new CreateRequest(archive, [source], CompressionPreset.Share with { Level = 0 }), ct: Ct);
        var bytes = File.ReadAllBytes(archive);
        var at = bytes.AsSpan().IndexOf("QQQQQQQQ"u8);
        bytes[at + 100] ^= 0xFF;
        File.WriteAllBytes(archive, bytes);

        await using var reader = await Engine.OpenAsync(archive, OpenOptions.Default, Ct);
        var result = await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]), ct: Ct);
        Assert.Equal("kaynak/hedef.txt", Assert.Single(result.Failed).EntryPath);
        Assert.Equal(302, result.Extracted);
        Assert.False(File.Exists(temp["çıkan/kaynak/hedef.txt"]));
        Assert.Equal("kaynak/hedef.txt", Assert.Single((await reader.TestAsync(ct: Ct)).Failed).EntryPath);
    }

    [Fact]
    public async Task Limits_AreSharedByAllThreads()
    {
        RequireSevenZip();
        using var temp = new TempDir();
        for (var i = 0; i < 40; i++)
            temp.WriteFile($"bomba/{i}.bin", new byte[2 << 20]);
        var archive = temp["bomba.zip"];
        await Engine.CreateAsync(new CreateRequest(archive, [temp["bomba"]], CompressionPreset.Share), ct: Ct);

        await using var reader = await Engine.OpenAsync(archive, OpenOptions.Default, Ct);
        // Her dosya sınırın altında; toplamları üstünde.
        var limits = ExtractionLimits.Default with { MaxTotalBytes = 20 << 20 };
        await Assert.ThrowsAsync<ExtractionLimitExceededException>(() =>
            reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]) { Limits = limits }, ct: Ct));
        Assert.InRange(Directory.GetFiles(temp["çıkan"], "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length), 0, 20 << 20);
    }

    [Fact]
    public async Task Cancellation_StopsEveryThread()
    {
        RequireSevenZip();
        using var temp = new TempDir();
        var source = BuildSource(temp);
        var archive = temp["test.zip"];
        await Engine.CreateAsync(new CreateRequest(archive, [source], CompressionPreset.Share), ct: Ct);
        await using (var reader = await Engine.OpenAsync(archive, OpenOptions.Default, Ct))
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                reader.TestAsync(null, new Callback(() => stop.Cancel()), stop.Token));
            // Okuyucu kullanılabilir kalır.
            Assert.True((await reader.TestAsync(ct: Ct)).Success);
        }
        File.Delete(archive); // açık tanıtıcı kalmadı
        Assert.False(File.Exists(archive));
    }

    [Fact]
    public void Plan_FallsBackToSequential_WhenOrderOrPasswordMatters()
    {
        var plain = Enumerable.Range(0, 50).Select(i => File_(i, $"k/{i}.txt")).ToList();
        Assert.NotNull(ExtractionPlan.Create(ArchiveFormat.Zip, plain, null, 8, 8L << 30));
        Assert.False(ExtractionPlan.HasNameConflicts(plain, null, Path.GetTempPath()));

        Assert.Null(ExtractionPlan.Create(ArchiveFormat.Zip, [.. plain, File_(50, "gizli", encrypted: true)], null, 8, 8L << 30));
        Assert.Null(ExtractionPlan.Create(ArchiveFormat.Zip, plain, null, 1, 8L << 30));
        Assert.Null(ExtractionPlan.Create(ArchiveFormat.Rar5, plain, null, 8, 8L << 30));
        Assert.Null(ExtractionPlan.Create(ArchiveFormat.Zip, [.. plain.Take(3)], null, 8, 8L << 30)); // 3 MB: değmez

        Assert.True(ExtractionPlan.HasNameConflicts([.. plain, File_(50, "K/7.TXT")], null, Path.GetTempPath()));
        Assert.True(ExtractionPlan.HasNameConflicts([.. plain, File_(50, "k/UZUNAD~1.txt")], null, Path.GetTempPath()));
    }

    [Fact]
    public void Plan_CoversEveryEntryExactlyOnce()
    {
        var entries = Enumerable.Range(0, 5000).Select(i => File_(i, $"{i}.bin", size: i * 1000L)).ToList();
        var plan = ExtractionPlan.Create(ArchiveFormat.Zip, entries, null, 24, 8L << 30)!;
        Assert.Equal(Enumerable.Range(0, 5000).Select(i => (uint)i), plan.Chunks.SelectMany(c => c).Order());
        Assert.All(plan.Chunks, c => Assert.Equal(c.Order(), c)); // 7-Zip artan sıra ister
        Assert.Equal(24, plan.Workers);
    }

    [Fact]
    public void Plan_LimitsSevenZipBlocksByDecoderMemory()
    {
        var blocks = Enumerable.Range(0, 24).Select(i => File_(i, $"{i}.bin", 1 << 30, block: i, method: "LZMA2:30")).ToList();
        Assert.Equal(7, ExtractionPlan.Create(ArchiveFormat.SevenZip, blocks, null, 24, 8L << 30)!.Workers);
        Assert.Null(ExtractionPlan.Create(ArchiveFormat.SevenZip, blocks, null, 24, 1L << 30));
        // Aynı bloktaki dosyalar bölünmez.
        Assert.Null(ExtractionPlan.Create(ArchiveFormat.SevenZip, [.. blocks.Select(b => b with { Block = 0 })], null, 24, 8L << 30));
    }

    [Theory]
    [InlineData("LZMA2:26", 32 + 64)]
    [InlineData("BCJ2 LZMA2:1536m LZMA:20:lc0:lp2", 32 + 4 + 1536 + 1)]
    [InlineData("PPMD:o32:mem256m", 32 + 256)]
    [InlineData("LZMA:192k", 32)]
    [InlineData("Copy", 32 + 4)]
    [InlineData(null, 32)]
    public void DecoderMemory_IsReadFromTheMethod(string? method, long megabytes) =>
        Assert.Equal(megabytes, ExtractionPlan.DecoderMemory(method) >> 20);

    private sealed class Collector(List<ArchiveProgress> reports) : IProgress<ArchiveProgress>
    {
        public void Report(ArchiveProgress value) => reports.Add(value);
    }

    private sealed class Callback(Action action) : IProgress<ArchiveProgress>
    {
        public void Report(ArchiveProgress value) => action();
    }
}
