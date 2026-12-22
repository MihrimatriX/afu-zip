using System.Diagnostics;
using AfuZip.Engine.SevenZip;

namespace AfuZip.Tests;

/// <summary>
/// Her sıkıştırma yöntemi Windows'ta gerçekten çalışıyor mu? "Arşiv oluştur" diyaloğunun sunduğu her biçim, yöntem ve
/// seviye (uçlar dahil), her preset, tek dosya biçimleri ve 7-Zip ZS'nin ek yöntemleri için: oluştur → arşivde istenen
/// yöntem mi kullanılmış (sessizce LZMA2'ye düşmemiş mi) → çıkar → içerik bayt bayt aynı mı → kendi testimiz ve 7z.exe ile
/// CRC testi. CI'de iki kez koşar: resmi 7-Zip ile ve 7-Zip ZS ile. AFUZIP_EXPECT_ZSTD=1 iken ZSTD testleri atlanmaz,
/// başarısız olur. AFUZIP_MATRIX_REPORT verilirse her başarılı deneme o dosyaya tablo satırı olarak yazılır.
/// </summary>
public class CompressionMatrixTests(ITestOutputHelper output)
{
    private static readonly SevenZipEngine Engine = new();
    private static readonly object ReportLock = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static bool ExpectZstd => Environment.GetEnvironmentVariable("AFUZIP_EXPECT_ZSTD") == "1";

    private static string SevenZipExe =>
        Path.Combine(Path.GetDirectoryName(Engine.LibraryPath ?? "") ?? "", "7z.exe");

    /// <summary>CreateArchiveViewModel.Formats ile aynı biçim/yöntem çiftleri; seviye kaydırıcısının uçları ve ortası.</summary>
    public static TheoryData<string, string, int> DialogCombinations()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var method in new[] { "LZMA2", "FLZMA2", "LZMA", "PPMd", "BZip2", "ZSTD", "BROTLI", "LZ4", "LZ5" })
            foreach (var level in new[] { 0, 1, 5, 9 })
                data.Add(".7z", method, level);
        data.Add(".7z", "Copy", 0);
        data.Add(".7z", "Copy", 9);

        foreach (var method in new[] { "Deflate", "Deflate64", "BZip2", "LZMA", "PPMd", "ZSTD" })
            foreach (var level in new[] { 0, 1, 5, 9 })
                data.Add(".zip", method, level);
        data.Add(".zip", "Copy", 0);
        data.Add(".zip", "Copy", 9);

        data.Add(".tar", "Copy", 0);
        foreach (var level in new[] { 0, 1, 6, 9 })
        {
            data.Add(".tar.gz", "Deflate", level);
            data.Add(".tar.xz", "LZMA2", level);
            data.Add(".tar.bz2", "BZip2", level);
        }
        foreach (var level in new[] { 0, 1, 3, 19, 22 })
            data.Add(".tar.zst", "ZSTD", level);
        return data;
    }

    [Theory]
    [MemberData(nameof(DialogCombinations))]
    public async Task Dialog_FormatMethodLevel_RoundTrips(string extension, string method, int level)
    {
        RequireSevenZip();
        var (format, tarWrapped) = Parse(extension);
        if (method is "ZSTD" or "FLZMA2" or "BROTLI" or "LZ4" or "LZ5")
            RequireZstd(Engine.CanWrite(format, method));

        // CreateArchiveViewModel.BuildPreset gibi: solid yalnızca 7z'de.
        var preset = new CompressionPreset("custom", $"{extension} {method}", format, method, level,
            Solid: format == ArchiveFormat.SevenZip, "test", TarWrapped: tarWrapped);
        // Seviye 0, 7z ve zip'te "sakla" demek: arayüz ve tahmin böyle varsayar, arşivde Copy/Store görünmeli.
        await RoundTripAsync(preset, extension, checkMethod: true, expectedMethod: preset.Stores ? "Copy" : method);
    }

    [Theory]
    [InlineData("fast")]
    [InlineData("balanced")]
    [InlineData("max")]
    [InlineData("ultra")]
    [InlineData("share")]
    [InlineData("dev")]
    public async Task Preset_RoundTrips(string id)
    {
        RequireSevenZip();
        if (ExpectZstd)
            Assert.True(Engine.HasZstd, $"7-Zip ZS bekleniyordu ama {Engine.LibraryPath} Zstandard yazamıyor.");

        // Uygulama ve sağ tık menüsü presetleri böyle seçer (ShellJob): ZSTD yoksa LZMA2'ye ya da Dengeli'ye düşer.
        var preset = CompressionPreset.ForEngines(id, hasSevenZip: true, Engine.HasZstd);
        var extension = preset.TarWrapped
            ? ".tar." + preset.Format switch
            {
                ArchiveFormat.Zstd => "zst",
                ArchiveFormat.GZip => "gz",
                ArchiveFormat.Xz => "xz",
                ArchiveFormat.BZip2 => "bz2",
                var other => throw new NotSupportedException(other.ToString()),
            }
            : preset.Format == ArchiveFormat.Zip ? ".zip" : ".7z";
        await RoundTripAsync(preset, extension, checkMethod: true);
    }

    [Fact]
    public async Task MaxPreset_ExeFiles_GetBranchFilter()
    {
        RequireSevenZip();
        using var temp = new TempDir();
        var source = BuildSource(temp);
        Assert.SkipUnless(File.Exists(Path.Combine(source, "program.exe")), "Kopyalanacak exe yok.");

        var archive = temp["exe.7z"];
        await Engine.CreateAsync(new CreateRequest(archive, [source], CompressionPreset.Maximum), ct: Ct);

        await using var reader = await Engine.OpenAsync(archive, OpenOptions.Default, Ct);
        var exe = reader.Entries.Single(e => e.Name == "program.exe");
        output.WriteLine($"program.exe yöntemi: {exe.Method}");
        // x64'te BCJ veya BCJ2, ARM64'te ARM64 filtresi: makine kodu atlama adresleri sıkıştırmadan önce düzeltilir.
        Assert.True(exe.Method is { } m && (m.Contains("BCJ", StringComparison.OrdinalIgnoreCase) ||
                                            m.Contains("ARM64", StringComparison.OrdinalIgnoreCase)),
            $"Maksimum'da exe filtresi beklenirdi; yöntem: {exe.Method}");
    }

    [Theory]
    [InlineData(".gz")]
    [InlineData(".xz")]
    [InlineData(".bz2")]
    [InlineData(".zst")]
    public async Task SingleFile_RoundTrips(string extension)
    {
        RequireSevenZip();
        if (extension == ".zst")
            RequireZstd(Engine.HasZstd);

        using var temp = new TempDir();
        var file = temp.WriteFile("türkçe.txt", TurkishText(4000));
        var archive = temp["türkçe.txt" + extension];
        var preset = CompressionPreset.ForPath(archive);
        var watch = Stopwatch.StartNew();
        await Engine.CreateAsync(new CreateRequest(archive, [file], preset), ct: Ct);
        watch.Stop();

        await using var reader = await new ArchiveOpener(new EngineRouter([Engine])).OpenAsync(archive, ct: Ct);
        var entry = Assert.Single(reader.Entries);
        var result = await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]), ct: Ct);
        Assert.True(result.Success, string.Join("; ", result.Failed));
        var extracted = Assert.Single(Directory.GetFiles(temp["çıkan"], "*", SearchOption.AllDirectories));
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(extracted));
        output.WriteLine($"{extension}: içteki ad '{entry.Path}', çıkan '{Path.GetFileName(extracted)}'");

        RunSevenZip("t", archive);
        Report(extension, preset.Method, preset.Level, entry.Method ?? reader.FormatName, new FileInfo(file).Length,
            new FileInfo(archive).Length, watch.Elapsed);
    }

    /// <summary>7-Zip ZS'nin 7z içinde sunduğu ek yöntemler, diyaloğun seviye aralığı dışındaki uçlarıyla.</summary>
    [Theory]
    [InlineData("BROTLI", 11)]
    [InlineData("LZ4", 12)]
    [InlineData("LZ5", 15)]
    [InlineData("LIZARD", 17)]
    [InlineData("LIZARD", 49)]
    [InlineData("ZSTD", 22)]
    public async Task SevenZip_ZsExtraMethods_RoundTrip(string method, int level)
    {
        RequireSevenZip();
        Assert.SkipUnless(Engine.EncoderMethods.Contains(method),
            $"{method} bu 7z.dll'de yok (7-Zip ZS gerekir). Var olanlar: {string.Join(", ", Engine.EncoderMethods.Order())}");

        var preset = new CompressionPreset("zs", method, ArchiveFormat.SevenZip, method, level, Solid: true, "test");
        await RoundTripAsync(preset, ".7z", checkMethod: true);
    }

    /// <summary>Okuma tarafı: Windows'un kendi makecab aracıyla MSZIP, LZX ve sıkıştırmasız CAB.</summary>
    [Theory]
    [InlineData("MSZIP")]
    [InlineData("LZX")]
    [InlineData("NONE")]
    public async Task Cab_FromMakecab_Extracts(string compression)
    {
        RequireSevenZip();
        var makecab = Path.Combine(Environment.SystemDirectory, "makecab.exe");
        Assert.SkipUnless(File.Exists(makecab), "makecab.exe yok.");

        using var temp = new TempDir();
        var file = temp.WriteFile("kaynak.txt", TurkishText(4000));
        var info = new ProcessStartInfo(makecab) { WorkingDirectory = temp.Path, RedirectStandardOutput = true, RedirectStandardError = true };
        // makecab'te sıkıştırmasız CAB bir CompressionType değil, ayrı bir yönerge: Compress=OFF.
        string[] directives = compression switch
        {
            "LZX" => ["/D", "CompressionType=LZX", "/D", "CompressionMemory=21"],
            "NONE" => ["/D", "Compress=OFF"],
            _ => ["/D", $"CompressionType={compression}"],
        };
        foreach (var arg in directives)
            info.ArgumentList.Add(arg);
        foreach (var arg in new[] { "/L", temp.Path, file, "test.cab" })
            info.ArgumentList.Add(arg);
        using (var process = Process.Start(info)!)
        {
            var log = await process.StandardOutput.ReadToEndAsync(Ct);
            await process.WaitForExitAsync(Ct);
            Assert.True(process.ExitCode == 0, log);
        }

        await using var reader = await new ArchiveOpener(new EngineRouter([Engine])).OpenAsync(temp["test.cab"], ct: Ct);
        Assert.Equal(ArchiveFormat.Cab, reader.Format);
        var entry = Assert.Single(reader.Entries);
        output.WriteLine($"CAB {compression}: {entry.Method}");
        var result = await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]), ct: Ct);
        Assert.True(result.Success, string.Join("; ", result.Failed));
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(temp["çıkan/kaynak.txt"]));
        Report(".cab (makecab)", compression, 0, entry.Method, new FileInfo(file).Length, new FileInfo(temp["test.cab"]).Length, TimeSpan.Zero);
    }

    // --- Ortak --------------------------------------------------------------------------------------

    private async Task RoundTripAsync(CompressionPreset preset, string extension, bool checkMethod, string? expectedMethod = null)
    {
        using var temp = new TempDir();
        var source = BuildSource(temp);
        var archive = temp["çıktı" + extension];

        var watch = Stopwatch.StartNew();
        await Engine.CreateAsync(new CreateRequest(archive, [source], preset), ct: Ct);
        watch.Stop();
        Assert.True(File.Exists(archive), "Arşiv oluşmadı.");

        // tar.* için dış sarmalayıcı: doğru biçimde ve tek parça (içinde tar) mı?
        if (preset.TarWrapped)
        {
            await using var outer = await Engine.OpenAsync(archive, OpenOptions.Default, Ct);
            Assert.Equal(SevenZipLibrary.HandlerName(preset.Format), outer.FormatName, ignoreCase: true);
            Assert.EndsWith(".tar", Assert.Single(outer.Entries).Path);
        }

        string? actualMethod;
        await using (var reader = await new ArchiveOpener(new EngineRouter([Engine])).OpenAsync(archive, ct: Ct))
        {
            Assert.Equal(preset.TarWrapped ? ArchiveFormat.Tar : preset.Format, reader.Format);
            var text = reader.Entries.Single(e => e.Path == "kaynak/metin/türkçe.txt");
            actualMethod = text.Method;
            if (checkMethod && preset.Format is ArchiveFormat.SevenZip or ArchiveFormat.Zip)
                AssertMethod(expectedMethod ?? preset.Method, actualMethod);

            var test = await reader.TestAsync(ct: Ct);
            Assert.True(test.Success, string.Join("; ", test.Failed));

            var result = await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]), ct: Ct);
            Assert.True(result.Success, string.Join("; ", result.Failed));
        }

        Assert.Equal(TempDir.Hashes(source), TempDir.Hashes(temp["çıkan/kaynak"]));
        Assert.True(Directory.Exists(temp["çıkan/kaynak/boş klasör"]), "Boş klasör kayboldu.");

        // Bağımsız doğrulama: aynı klasördeki 7z.exe arşivi kendisi test eder.
        RunSevenZip("t", archive);

        var input = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Report(extension, preset.Method, preset.Level, actualMethod, input, new FileInfo(archive).Length, watch.Elapsed);
    }

    /// <summary>Metin dosyasının yöntemi istenen mi? "PPMD:o6:mem16m", "BCJ LZMA2:24" gibi adların ilk parçasına bakılır.</summary>
    private static void AssertMethod(string requested, string? actual)
    {
        string[] accepted = requested.ToUpperInvariant() switch
        {
            "COPY" or "STORE" => ["Copy", "Store"],
            // Fast LZMA2 ayrı bir kodlayıcı ama çıktısı standart LZMA2 akışıdır; okurken LZMA2 görünür.
            "FLZMA2" => ["FLZMA2", "LZMA2"],
            var name => [name],
        };
        var names = (actual ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split(':')[0]);
        Assert.True(names.Any(n => accepted.Contains(n, StringComparer.OrdinalIgnoreCase)),
            $"İstenen yöntem {requested}, arşivde '{actual}' kullanılmış.");
    }

    /// <summary>Karışık içerik: sıkışan metin ve kod, sıkışmayan rastgele veri, sıfırlar, boş dosya, boş klasör ve gerçek bir exe.</summary>
    private static string BuildSource(TempDir temp)
    {
        temp.WriteFile("kaynak/metin/türkçe.txt", TurkishText(6000));
        temp.WriteFile("kaynak/kod/Oyuncu.cs",
            string.Concat(Enumerable.Range(0, 3000).Select(i => $"public sealed class Oyuncu{i} {{ public int Can {{ get; set; }} = {i}; }}\n")));
        temp.WriteFile("kaynak/rastgele.bin", ManagedEngineTests.RandomBytes(256 * 1024));
        temp.WriteFile("kaynak/sıfır.bin", new byte[512 * 1024]);
        temp.WriteFile("kaynak/boş.txt", "");
        Directory.CreateDirectory(temp["kaynak/boş klasör"]);
        if (OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe && File.Exists(exe))
            File.Copy(exe, temp["kaynak/program.exe"]);
        return temp["kaynak"];
    }

    private static string TurkishText(int lines) =>
        string.Concat(Enumerable.Range(0, lines).Select(i => $"{i,5}: Çağrı ışığı söndürdü; güneş öğleyin yükseldi. ŞĞÜÖÇİ ı\n"));

    private static (ArchiveFormat Format, bool TarWrapped) Parse(string extension) => extension switch
    {
        ".7z" => (ArchiveFormat.SevenZip, false),
        ".zip" => (ArchiveFormat.Zip, false),
        ".tar" => (ArchiveFormat.Tar, false),
        ".tar.gz" => (ArchiveFormat.GZip, true),
        ".tar.xz" => (ArchiveFormat.Xz, true),
        ".tar.bz2" => (ArchiveFormat.BZip2, true),
        ".tar.zst" => (ArchiveFormat.Zstd, true),
        _ => throw new ArgumentOutOfRangeException(nameof(extension), extension, null),
    };

    private static void RequireSevenZip()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "7z.dll yalnızca Windows'ta yüklenir.");
        Assert.SkipUnless(Engine.IsAvailable, "7z.dll bulunamadı (7-Zip kurun veya AFUZIP_7Z_DLL ayarlayın).");
    }

    private static void RequireZstd(bool available)
    {
        if (available)
            return;
        if (ExpectZstd)
            Assert.Fail($"AFUZIP_EXPECT_ZSTD=1 ama {Engine.LibraryPath} Zstandard yazamıyor.");
        Assert.Skip("Zstandard için 7-Zip ZS gerekir.");
    }

    private static void RunSevenZip(params string[] args)
    {
        if (!File.Exists(SevenZipExe))
            return;
        var info = new ProcessStartInfo(SevenZipExe) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"7z.exe {string.Join(' ', args)}: {stderr}\n{stdout.Result}");
    }

    private void Report(string format, string method, int level, string? actual, long input, long packed, TimeSpan elapsed)
    {
        var ratio = input > 0 ? 100.0 * packed / input : 0;
        var row = $"| {format} | {method} | {level} | {actual ?? "—"} | {input / 1024:N0} KB → {packed / 1024:N0} KB ({ratio:F0}%) | {elapsed.TotalMilliseconds:F0} ms |";
        output.WriteLine(row);
        if (Environment.GetEnvironmentVariable("AFUZIP_MATRIX_REPORT") is not { Length: > 0 } path)
            return;
        lock (ReportLock)
        {
            if (!File.Exists(path))
                File.WriteAllText(path,
                    $"### Sıkıştırma matrisi ({Engine.LibraryPath})\n\n" +
                    "| Biçim | Yöntem | Seviye | Arşivdeki yöntem | Boyut | Süre |\n| --- | --- | --- | --- | --- | --- |\n");
            File.AppendAllText(path, row + "\n");
        }
    }
}
