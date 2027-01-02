using System.Text;
using AfuZip.Engine.Zpaq;

namespace AfuZip.Tests;

/// <summary>ZPAQ (zpaqfranz) liste ayrıştırıcısı ve uçtan uca oluşturma/açma/çıkarma/test/şifreleme testleri.</summary>
public class ZpaqEngineTests
{
    private static readonly ZpaqEngine Engine = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Parser_ReadsFranzOutput_WithTurkishNamesSpacesAndGroupedSizes()
    {
        const string sample = """
            zpaqfranz v67.1z-NAS8,-L4,(2026-12-30)

            <<test.zpaq>>:
            1 versions, 6 files, 1.466 bytes (1.43 KB)


               Date      Time         Size Ratio Name
            ---------- -------- ---------- ----- -----
            2027-01-02 06:52:22 [  120.037   dir # src/
            2027-01-02 06:50:16 [        8   dir # src/alt klasör/
            2027-01-02 06:50:16          8    0% + src/alt klasör/dosya 1.txt
            2027-01-02 06:50:16 [        0   dir # src/boş/
            2027-01-02 06:52:22    120.000    1% + src/buyuk.bin
            2027-01-02 06:50:16         29 >999% + src/çiçek.txt
            2027-01-02 06:50:16         10   50% - src/silinmis.txt

                          120.037 (117.22 KB) of 120.037 (117.22 KB) in 6 files shown
            """;

        var entries = ZpaqListParser.Parse(sample, isEncrypted: false);
        Assert.Equal(6, entries.Count);
        Assert.True(entries[0].IsDirectory);
        Assert.Equal("src", entries[0].Path);

        var spaced = entries.Single(e => e.Path == "src/alt klasör/dosya 1.txt");
        Assert.False(spaced.IsDirectory);
        Assert.Equal(8, spaced.Size);
        Assert.Equal("ZPAQ", spaced.Method);

        var big = entries.Single(e => e.Path == "src/buyuk.bin");
        Assert.Equal(120_000, big.Size);

        var turkish = entries.Single(e => e.Path == "src/çiçek.txt");
        Assert.Equal(29, turkish.Size);
        Assert.DoesNotContain(entries, e => e.Path.Contains("silinmis"));
    }

    [Fact]
    public void Parser_ReadsClassicZpaqOutput()
    {
        const string sample = """
            test.zpaq: 1 versions, 2 files
            - 2026-12-01 10:20:30            0 d src/
            - 2026-12-01 10:20:30         1024 a src/readme.md
            """;

        var entries = ZpaqListParser.Parse(sample, isEncrypted: true);
        Assert.Equal(2, entries.Count);
        Assert.True(entries[0].IsDirectory);
        Assert.Equal("src", entries[0].Path);
        Assert.Equal(1024, entries[1].Size);
        Assert.True(entries[1].IsEncrypted);
    }

    [Fact]
    public async Task Zpaq_CreateListOpenExtractAndTest_RoundTrips()
    {
        Assert.SkipUnless(Engine.IsAvailable, "zpaqfranz bulunamadı (AFUZIP_ZPAQ_EXE ayarlayın).");

        using var temp = new TempDir();
        temp.WriteFile("kaynak/çiçek.txt", "Merhaba ZPAQ! ŞĞÜÖÇİ\n");
        temp.WriteFile("kaynak/alt klasör/veri.txt", string.Concat(Enumerable.Range(0, 500).Select(i => $"satır {i}\n")));
        Directory.CreateDirectory(temp["kaynak/boş klasör"]);

        var archive = temp["arsiv.zpaq"];
        var preset = CompressionPreset.Zpaq with { Level = 2 };
        await Engine.CreateAsync(new CreateRequest(archive, [temp["kaynak"]], preset, Threads: 2), ct: Ct);

        Assert.True(File.Exists(archive));
        Assert.Equal(ArchiveFormat.Zpaq, FormatSniffer.Detect(archive));

        var opener = new ArchiveOpener(new EngineRouter([Engine]));
        await using var reader = await opener.OpenAsync(archive, ct: Ct);
        Assert.Equal(ArchiveFormat.Zpaq, reader.Format);
        Assert.Contains(reader.Entries, e => e.Path == "kaynak/çiçek.txt");
        Assert.Contains(reader.Entries, e => e.Path == "kaynak/alt klasör/veri.txt");

        var textEntry = reader.Entries.Single(e => e.Path == "kaynak/çiçek.txt");
        await using (var stream = await reader.OpenEntryAsync(textEntry.Index, Ct))
        using (var sr = new StreamReader(stream, Encoding.UTF8))
            Assert.Equal("Merhaba ZPAQ! ŞĞÜÖÇİ\n", await sr.ReadToEndAsync(Ct));

        var test = await reader.TestAsync(ct: Ct);
        Assert.True(test.Success, string.Join("; ", test.Failed));
        Assert.Equal(2, test.Tested);

        var extracted = await reader.ExtractAsync(null, new ExtractionOptions(temp["çıkan"]), ct: Ct);
        Assert.True(extracted.Success, string.Join("; ", extracted.Failed));
        Assert.Equal(TempDir.Hashes(temp["kaynak"]), TempDir.Hashes(temp["çıkan/kaynak"]));
        Assert.True(Directory.Exists(temp["çıkan/kaynak/boş klasör"]));
    }

    [Fact]
    public async Task Zpaq_EncryptedArchive_RejectsWrongPassword_AndOpensWithCorrectPassword()
    {
        Assert.SkipUnless(Engine.IsAvailable, "zpaqfranz bulunamadı (AFUZIP_ZPAQ_EXE ayarlayın).");

        using var temp = new TempDir();
        temp.WriteFile("gizli/not.txt", "gizli içerik 42");
        var archive = temp["sifreli.zpaq"];
        var preset = CompressionPreset.Zpaq with { Level = 1 };

        await Engine.CreateAsync(new CreateRequest(archive, [temp["gizli"]], preset, Password: "Parola123", Threads: 2), ct: Ct);
        Assert.True(File.Exists(archive));

        // Parolasız ve yanlış parolayla ArchivePasswordException atmalı.
        await Assert.ThrowsAsync<ArchivePasswordException>(() =>
            Engine.OpenAsync(archive, OpenOptions.Default, Ct));
        await Assert.ThrowsAsync<ArchivePasswordException>(() =>
            Engine.OpenAsync(archive, new OpenOptions(Passwords: new StaticPasswordProvider("Yanlis")), Ct));

        // Doğru parolayla açılıp birebir çıkmalı.
        await using var reader = await Engine.OpenAsync(archive, new OpenOptions(Passwords: new StaticPasswordProvider("Parola123")), Ct);
        var entry = reader.Entries.Single(e => !e.IsDirectory);
        Assert.True(entry.IsEncrypted);
        var result = await reader.ExtractAsync(null, new ExtractionOptions(temp["out"]), ct: Ct);
        Assert.True(result.Success);
        Assert.Equal("gizli içerik 42", File.ReadAllText(temp["out/gizli/not.txt"]));
    }
}
