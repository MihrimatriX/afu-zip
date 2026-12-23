using AfuZip.Engine.Managed;
using AfuZip.Engine.SevenZip;

namespace AfuZip.Tests;

/// <summary>İlerleme penceresinin gösterdiği bilgi: hangi dosya işleniyor, kaçıncı dosyada.</summary>
public class ProgressTests
{
    private const int FileCount = 121;
    private static readonly SevenZipEngine SevenZip = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string BuildSource(TempDir temp)
    {
        for (var i = 0; i < FileCount - 1; i++)
            temp.WriteFile($"kaynak/k{i % 5}/dosya{i}.txt", string.Concat(Enumerable.Repeat($"satır {i} çğış\n", 40 + i * 9)));
        temp.WriteFile("kaynak/büyük.bin", ManagedEngineTests.RandomBytes(9_000_000));
        Directory.CreateDirectory(temp["kaynak/boş klasör"]);
        return temp["kaynak"];
    }

    [Theory]
    [InlineData(".7z", "LZMA2", true)]   // tek blok: sırayla
    [InlineData(".7z", "LZMA2", false)]  // çok blok: paralel
    [InlineData(".zip", "Deflate", false)]
    [InlineData(".tar.xz", "LZMA2", true)] // iki aşama
    public async Task SevenZip_NamesTheCurrentFile(string extension, string method, bool solid)
    {
        Assert.SkipUnless(SevenZip.IsAvailable, "7z.dll bulunamadı.");
        var format = extension switch { ".7z" => ArchiveFormat.SevenZip, ".zip" => ArchiveFormat.Zip, _ => ArchiveFormat.Xz };
        await RoundTripAsync(SevenZip, extension, new CompressionPreset("t", method, format, method, 1, solid, "") { TarWrapped = extension.StartsWith(".tar") });
    }

    [Theory]
    [InlineData(".zip", ArchiveFormat.Zip)]
    [InlineData(".tar.gz", ArchiveFormat.GZip)]
    public async Task ManagedEngine_NamesTheCurrentFile(string extension, ArchiveFormat format) =>
        await RoundTripAsync(new ManagedEngine(), extension, new CompressionPreset("t", "Deflate", format, "Deflate", 1, false, "") { TarWrapped = extension.StartsWith(".tar") });

    private static async Task RoundTripAsync(IArchiveEngine engine, string extension, CompressionPreset preset)
    {
        using var temp = new TempDir();
        var source = BuildSource(temp);
        var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(temp.Path, f).Replace('\\', '/')).ToHashSet();
        Assert.Equal(FileCount, files.Count);
        var archive = temp["test" + extension];

        var created = new Collector();
        await engine.CreateAsync(new CreateRequest(archive, [source], preset), created, Ct);
        // İki aşamalı biçimlerde ikinci aşama (ara tar'ın sıkıştırılması) dosya saymaz.
        AssertFollowsFiles(created.Reports.TakeWhile((r, i) => i == 0 || r.FileCount > 0 || created.Reports[i - 1].FileCount == 0).ToList(), files);

        // Uygulamanın açtığı yol: tar.xz, tar.gz içindeki tar doğrudan görünür.
        await using var reader = await new ArchiveOpener(new EngineRouter([engine])).OpenAsync(archive, ct: Ct);
        var extracted = new Collector();
        Assert.True((await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]), extracted, Ct)).Success);
        AssertFollowsFiles(extracted.Reports, files);

        var tested = new Collector();
        Assert.True((await reader.TestAsync(null, tested, Ct)).Success);
        AssertFollowsFiles(tested.Reports, files);

        // Seçilen dosyalar: yalnızca onlar sayılır, atlananların adı görünmez.
        var some = reader.Entries.Where(e => !e.IsDirectory && e.Path.Contains("/k3/")).ToList();
        var partial = new Collector();
        await reader.ExtractAsync(some.Select(e => e.Index).ToList(), new ExtractionOptions(temp["kısmi"]), partial, Ct);
        AssertFollowsFiles(partial.Reports, some.Select(e => e.Path).ToHashSet());
    }

    private static void AssertFollowsFiles(IReadOnlyList<ArchiveProgress> reports, HashSet<string> files)
    {
        Assert.NotEmpty(reports);
        var named = reports.Where(r => r.CurrentItem is not null).ToList();
        Assert.All(named, r => Assert.Contains(r.CurrentItem!, files));
        Assert.All(named, r => Assert.InRange(r.FileNumber, 1, r.FileCount));
        Assert.All(named, r => Assert.Equal(files.Count, r.FileCount));
        Assert.Equal(named.Select(r => r.FileNumber).Order(), named.Select(r => r.FileNumber)); // geri gitmez
        Assert.Equal(files.Count, named[^1].FileNumber);
    }

    [Fact]
    public async Task Task_ShowsWhichFileOfHowMany()
    {
        var steps = new SemaphoreSlim(0);
        var reported = new SemaphoreSlim(0);
        ArchiveProgress[] values =
        [
            new(42, 100, "src/Oyun/Oyuncu.cs", 45, 1312),
            new(60, 100, null, 46, 1312),        // ad bilinmiyorsa sonuncusu kalır
            new(9_999, 10_000, "son.txt", 1312, 1312), // bitmeden %100 denmez
            new(80, 100, "tek.bin", 1, 1),       // tek dosyada sayı söylenmez
        ];
        var task = new TaskQueue().Enqueue("iş", async (progress, ct) =>
        {
            foreach (var value in values)
            {
                progress.Report(value);
                reported.Release();
                await steps.WaitAsync(ct);
            }
            return "Bitti.";
        });

        async Task NextAsync() => Assert.True(await reported.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        await NextAsync();
        Assert.Equal("src/Oyun/Oyuncu.cs", task.CurrentItem);
        Assert.StartsWith($"%42 · 45 / {1312:N0} dosya", task.StatusText);
        steps.Release();
        await NextAsync();
        Assert.Equal("src/Oyun/Oyuncu.cs", task.CurrentItem);
        Assert.StartsWith($"%60 · 46 / {1312:N0} dosya", task.StatusText);
        steps.Release();
        await NextAsync();
        Assert.StartsWith("%99 · ", task.StatusText);
        steps.Release();
        await NextAsync();
        Assert.Equal("tek.bin", task.CurrentItem);
        Assert.DoesNotContain("dosya", task.StatusText);
        steps.Release();
        await task.Completion.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal("Bitti.", task.StatusText);
    }

    private sealed class Collector : IProgress<ArchiveProgress>
    {
        public List<ArchiveProgress> Reports { get; } = [];
        public void Report(ArchiveProgress value) => Reports.Add(value);
    }
}
