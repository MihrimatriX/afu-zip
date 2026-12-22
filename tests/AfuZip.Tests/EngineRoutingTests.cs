using System.IO.Compression;
using AfuZip.Engine.SevenZip;

namespace AfuZip.Tests;

/// <summary>
/// İki motorun iş bölümü: resmî 7-Zip açar, 7-Zip ZS yalnızca onun yapamadığını yapar. Uygulama yalnızca kendi
/// klasöründeki DLL'lerle çalışmalı.
/// </summary>
public class EngineRoutingTests
{
    private static readonly SevenZipEngine Engine = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static void RequireBoth()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "7z.dll yalnızca Windows'ta yüklenir.");
        Assert.SkipUnless(Engine.IsAvailable && Engine.ExtendedLibraryPath is not null, "İki motor da gerekir (tools/fetch-engine.ps1).");
    }

    [Fact]
    public void BundledEngines_AreLoadedFromTheAppFolder()
    {
        RequireBoth();
        Assert.SkipWhen(Environment.GetEnvironmentVariable("AFUZIP_7Z_DLL") is { Length: > 0 }, "Motor ortam değişkeniyle seçilmiş.");
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "7z.dll"), Engine.LibraryPath, ignoreCase: true);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "7z-zs.dll"), Engine.ExtendedLibraryPath, ignoreCase: true);
        // Lisansları olmadan dağıtılamazlar.
        foreach (var license in new[] { "7-Zip-License.txt", "7-Zip-ZS-License.txt", "7-Zip-ZS-codecs.txt" })
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, license)), license);
    }

    [Fact]
    public void Together_TheyWriteEveryMethod()
    {
        RequireBoth();
        foreach (var method in new[] { "LZMA2", "FLZMA2", "LZMA", "PPMD", "BZip2", "Deflate", "ZSTD", "BROTLI", "LZ4", "LZ5", "LIZARD", "Copy" })
            Assert.True(Engine.CanWrite(ArchiveFormat.SevenZip, method), method);
        foreach (var method in new[] { "Deflate", "Deflate64", "BZip2", "LZMA", "PPMD", "ZSTD", "Store" })
            Assert.True(Engine.CanWrite(ArchiveFormat.Zip, method), method);
        // Kodlayıcısı DLL'de var ama zip biçiminde yeri yok.
        Assert.False(Engine.CanWrite(ArchiveFormat.Zip, "BROTLI"));
        Assert.True(Engine.HasZstd);
    }

    [Theory]
    [InlineData("FLZMA2")]
    [InlineData("LZMA2")]
    public async Task StandardMethods_AreReadByTheOfficialEngineAlone(string method)
    {
        RequireBoth();
        using var temp = new TempDir();
        temp.WriteFile("kaynak/a.txt", string.Concat(Enumerable.Repeat("standart akış ", 200_000)));
        temp.WriteFile("kaynak/b.bin", ManagedEngineTests.RandomBytes(1_400_000)); // 1 ile 1,5 MB arası: 3·2^n sözlük
        var archive = temp["test.7z"];
        await Engine.CreateAsync(new CreateRequest(archive, [temp["kaynak"]],
            new CompressionPreset("t", method, ArchiveFormat.SevenZip, method, 9, true, "", Dictionary: 1L << 30, WordSize: 273)), ct: Ct);

        // Yalnız resmî 7-Zip: arşivi 7-Zip ile açan alıcının durumu.
        var official = SevenZipLibrary.TryLoad([Engine.LibraryPath!])!;
        await using var reader = SevenZipReader.Open(official, archive, OpenOptions.Default, Ct);
        Assert.All(reader.Entries.Where(e => e.Size > 0), e => Assert.Contains("LZMA2", e.Method));
        var result = await reader.TestAsync(ct: Ct);
        Assert.True(result.Success, string.Join("; ", result.Failed));
    }

    [Theory]
    [InlineData("LZ4", 5)]
    [InlineData("BROTLI", 5)]
    [InlineData("LIZARD", 22)]
    public async Task UnknownMethods_AreReopenedWithTheExtendedEngine_WithoutAskingThePasswordTwice(string method, int level)
    {
        RequireBoth();
        using var temp = new TempDir();
        temp.WriteFile("kaynak/a.txt", string.Concat(Enumerable.Repeat("gizli satır\n", 5000)));
        var archive = temp["test.7z"];
        await Engine.CreateAsync(new CreateRequest(archive, [temp["kaynak"]],
            new CompressionPreset("t", method, ArchiveFormat.SevenZip, method, level, true, ""), Password: "p1", EncryptHeaders: true), ct: Ct);

        var passwords = new CountingPasswordProvider("p1");
        await using var reader = await Engine.OpenAsync(archive, new OpenOptions(Passwords: passwords), Ct);
        Assert.StartsWith(method, reader.Entries.Single(e => e.Name == "a.txt").Method!, StringComparison.OrdinalIgnoreCase);
        var result = await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]), ct: Ct);
        Assert.True(result.Success, string.Join("; ", result.Failed));
        Assert.Equal(TempDir.Hashes(temp["kaynak"]), TempDir.Hashes(temp["çıkan/kaynak"]));
        Assert.Equal(1, passwords.Calls);
    }

    [Theory]
    [InlineData("LZMA2 AES", false)]
    [InlineData("BCJ2 LZMA2:24 7zAES:19", false)]
    [InlineData("PPMD:o6:mem16m", false)]
    [InlineData("4F71104", true)]
    [InlineData("BCJ 04F71102:v1.5 7zAES:19", true)]
    [InlineData(null, false)]
    public void UnknownMethodIds_AreRecognized(string? method, bool unknown) =>
        Assert.Equal(unknown, SevenZipEngine.HasUnknownMethod(method));

    [Fact]
    public async Task Lz4AndBrotliFiles_Open()
    {
        RequireBoth();
        using var temp = new TempDir();
        // LZ4 çerçevesi: sihirli sayı, tek sıkıştırılmamış blok ("merhaba"), bitiş işareti.
        temp.WriteFile("a.txt.lz4", [0x04, 0x22, 0x4D, 0x18, 0x60, 0x40, 0x82, 7, 0, 0, 0x80, .. "merhaba"u8, 0, 0, 0, 0]);
        using (var brotli = new BrotliStream(File.Create(temp["b.txt.br"]), CompressionLevel.Optimal))
            brotli.Write("merhaba"u8);

        var opener = new ArchiveOpener(new EngineRouter([Engine]));
        foreach (var file in new[] { "a.txt.lz4", "b.txt.br" })
        {
            await using var reader = await opener.OpenAsync(temp[file], ct: Ct);
            var entry = Assert.Single(reader.Entries);
            await using var stream = await reader.OpenEntryAsync(entry.Index, Ct);
            Assert.Equal("merhaba", await new StreamReader(stream).ReadToEndAsync(Ct));
        }
    }

    [Fact]
    public async Task CorruptArchive_IsRejected()
    {
        RequireBoth();
        using var temp = new TempDir();
        temp.WriteFile("a.txt", new string('a', 5000));
        var archive = temp["bozuk.7z"];
        await Engine.CreateAsync(new CreateRequest(archive, [temp["a.txt"]], CompressionPreset.Balanced), ct: Ct);
        var bytes = File.ReadAllBytes(archive);
        bytes[12] ^= 0xFF; // başlık CRC'si
        File.WriteAllBytes(archive, bytes);
        await Assert.ThrowsAnyAsync<Exception>(() => Engine.OpenAsync(archive, OpenOptions.Default, Ct));
    }

    private sealed class CountingPasswordProvider(string password) : IPasswordProvider
    {
        public int Calls { get; private set; }

        public ValueTask<string?> GetPasswordAsync(string archivePath, CancellationToken ct = default)
        {
            Calls++;
            return ValueTask.FromResult<string?>(password);
        }
    }
}
