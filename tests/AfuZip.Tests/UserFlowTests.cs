using AfuZip.Engine.SevenZip;

namespace AfuZip.Tests;

/// <summary>Kullanıcının gördüğü davranışlar: parola yeniden sorulur, başarısız iş çöp bırakmaz, metinler doğru sayar.</summary>
public class UserFlowTests
{
    private static readonly SevenZipEngine Engine = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // --- Parola ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("7z", true)]   // adlar gizli: yanlış parola açarken istisna olur
    [InlineData("7z", false)]  // adlar açık: yanlış parola hiçbir dosyası çıkmamış bir sonuçtur
    [InlineData("zip", false)]
    public async Task WrongPassword_IsAskedAgain_AndLeavesOneFolder(string format, bool hideNames)
    {
        Assert.SkipUnless(Engine.IsAvailable, "7z.dll bulunamadı.");
        using var temp = new TempDir();
        temp.WriteFile("kaynak/a.txt", new string('a', 5000));
        temp.WriteFile("kaynak/alt/b.txt", new string('b', 5000));
        var archive = temp[$"gizli.{format}"];
        await Engine.CreateAsync(new CreateRequest(archive, [temp["kaynak"]],
            format == "zip" ? CompressionPreset.Share : CompressionPreset.Balanced.ToLzma2(), "dogru", hideNames), ct: Ct);

        var user = new TypingUser("yanlış", "yine yanlış", "dogru");
        var folder = SmartExtract.FolderFor(Path.GetFileName(archive), temp.Path);
        await using var reader = await user.RetryAsync(() => Engine.OpenAsync(archive, new OpenOptions(Passwords: user), Ct));
        var result = await user.RetryAsync(
            () => SmartExtract.CleanUpOnFailureAsync(folder,
                () => reader.ExtractAsync(null, new ExtractionOptions(folder) { Passwords = user }, null, Ct)),
            r => r.Extracted == 0);

        Assert.True(result.Success);
        Assert.Equal(2, result.Extracted);
        Assert.Equal(2, user.Rejections);
        Assert.Equal(TempDir.Hashes(temp["kaynak"]), TempDir.Hashes(Path.Combine(folder, "kaynak")));
        Assert.Equal(["gizli", "kaynak"], Directory.GetDirectories(temp.Path).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task ZipPassword_WithTurkishLetters_IsExplained_AndSevenZipAcceptsIt()
    {
        Assert.SkipUnless(Engine.IsAvailable, "7z.dll bulunamadı.");
        using var temp = new TempDir();
        temp.WriteFile("a.txt", "gizli");
        CreateRequest Request(string name, CompressionPreset preset, string password) => new(temp[name], [temp["a.txt"]], preset, password);

        var refused = await Assert.ThrowsAsync<NotSupportedException>(() =>
            Engine.CreateAsync(Request("a.zip", CompressionPreset.Share, "şifre"), ct: Ct));
        Assert.Contains("Türkçe harf", refused.Message);
        Assert.False(File.Exists(temp["a.zip"]));
        await Engine.CreateAsync(Request("a.7z", CompressionPreset.Balanced.ToLzma2(), "şifre"), ct: Ct);

        // Sınır motorun gerçek sınırıyla aynı: 99 karakter yazılır, 100 yazılmaz.
        await Engine.CreateAsync(Request("b.zip", CompressionPreset.Share, new string('x', 99)), ct: Ct);
        Assert.NotNull(ArchivePasswordRules.Problem(ArchiveFormat.Zip, new string('x', 100)));
        Assert.Null(ArchivePasswordRules.Problem(ArchiveFormat.Zip, "A1! ~"));
    }

    [Fact]
    public async Task DecliningThePassword_StopsAndLeavesNoFolder()
    {
        Assert.SkipUnless(Engine.IsAvailable, "7z.dll bulunamadı.");
        using var temp = new TempDir();
        temp.WriteFile("kaynak/a.txt", "gizli");
        var archive = temp["gizli.7z"];
        await Engine.CreateAsync(new CreateRequest(archive, [temp["kaynak"]], CompressionPreset.Balanced.ToLzma2(), "doğru"), ct: Ct);

        var user = new TypingUser("yanlış", null);
        var folder = temp["gizli"];
        await using var reader = await Engine.OpenAsync(archive, new OpenOptions(Passwords: user), Ct);
        var declined = await Assert.ThrowsAsync<ArchivePasswordException>(() => user.RetryAsync(
            () => SmartExtract.CleanUpOnFailureAsync(folder,
                () => reader.ExtractAsync(null, new ExtractionOptions(folder) { Passwords = user }, null, Ct)),
            r => r.Extracted == 0));

        Assert.False(declined.WasProvided);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Retry_DoesNotRepeatWorkThatFailedForAnotherReason()
    {
        var runs = 0;
        var result = await PasswordRetry.RunAsync(() => 0, () => Task.FromResult(++runs), nothingDone: _ => true);
        Assert.Equal(1, result);

        // Parola yeniden sorulamıyorsa (ret sayısı artmıyorsa) sonsuz döngü yerine istisna çıkar.
        await Assert.ThrowsAsync<ArchivePasswordException>(() =>
            PasswordRetry.RunAsync<int>(() => 0, () => throw new ArchivePasswordException("x.7z", wasProvided: true)));
    }

    [Fact]
    public async Task Task_DeclinedPasswordIsCanceled_WrongPasswordIsFailed()
    {
        var queue = new TaskQueue();
        var declined = queue.Enqueue("a", (_, _) => throw new ArchivePasswordException("a.7z", wasProvided: false), ArchiveTaskKind.Extract);
        var wrong = queue.Enqueue("b", (_, _) => throw new ArchivePasswordException(Path.Combine("gizli klasör", "b.7z"), wasProvided: true));
        await Task.WhenAll(declined.Completion, wrong.Completion).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(ArchiveTaskState.Canceled, declined.State);
        Assert.Equal(ArchiveTaskKind.Extract, declined.Kind);
        Assert.Equal(ArchiveTaskState.Failed, wrong.State);
        Assert.Equal("Parola yanlış: b.7z", wrong.Message);
    }

    // --- Görev metinleri -------------------------------------------------------------------------

    [Fact]
    public async Task Task_TextsFollowTheState()
    {
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = new TaskQueue().Enqueue("iş", async (progress, ct) =>
        {
            progress.Report(new ArchiveProgress(42, 100));
            reported.SetResult();
            await finish.Task.WaitAsync(ct);
            return "Bitti.";
        });

        await reported.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal("%42", task.PercentText);
        task.Pause();
        Assert.Equal("Duraklatıldı · %42", task.StatusText);
        Assert.Equal("%42", task.PercentText);
        task.Resume();
        finish.SetResult();
        await task.Completion.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal("%100", task.PercentText);
        Assert.Equal("Bitti.", task.StatusText);
    }

    [Fact]
    public void Results_MentionOnlyWhatHappened()
    {
        var result = new ExtractionResult();
        result.AddDirectory();
        Assert.Equal("1 klasör çıkarıldı.", result.ToString());
        result.AddExtracted();
        result.AddExtracted();
        Assert.Equal("2 dosya çıkarıldı.", result.ToString());
        result.AddFailed("a", "CRC");
        Assert.Equal("2 dosya çıkarıldı, 1 dosya çıkarılamadı.", result.ToString());

        var test = new Core.TestResult();
        test.AddTested();
        Assert.Equal("Arşiv sağlam: 1 dosya denetlendi.", test.ToString());
        test.AddFailed("a", "CRC");
        Assert.Equal("1 dosya bozuk, 1 dosya sağlam.", test.ToString());
    }

    // --- Başarısız işin temizliği ------------------------------------------------------------------

    [Fact]
    public async Task CleanUp_RemovesOnlyEmptySkeletonOfItsOwnFolder()
    {
        using var temp = new TempDir();
        Task<ExtractionResult> Fail(string folder, bool writeFile)
        {
            Directory.CreateDirectory(Path.Combine(folder, "alt", "daha alt"));
            if (writeFile)
                File.WriteAllText(Path.Combine(folder, "alt", "kalan.txt"), "x");
            var result = new ExtractionResult();
            result.AddFailed("a", "bozuk");
            return Task.FromResult(result);
        }

        var empty = temp["boş"];
        await SmartExtract.CleanUpOnFailureAsync(empty, () => Fail(empty, writeFile: false));
        Assert.False(Directory.Exists(empty));

        var kept = temp["dosyalı"];
        await SmartExtract.CleanUpOnFailureAsync(kept, () => Fail(kept, writeFile: true));
        Assert.True(File.Exists(Path.Combine(kept, "alt", "kalan.txt")));

        // Kullanıcının kendi klasörüne çıkarılıyorsa (null) boş kalsa bile dokunulmaz.
        var users = temp["kullanıcının"];
        await SmartExtract.CleanUpOnFailureAsync(null, () => Fail(users, writeFile: false));
        Assert.True(Directory.Exists(users));

        var thrown = temp["istisna"];
        await Assert.ThrowsAsync<IOException>(() => SmartExtract.CleanUpOnFailureAsync(thrown, () =>
        {
            Directory.CreateDirectory(thrown);
            throw new IOException("disk dolu");
        }));
        Assert.False(Directory.Exists(thrown));
    }

    // --- Kartlar ve simgeler -----------------------------------------------------------------------

    [Theory]
    [InlineData(2L << 20)]
    [InlineData(500L << 20)]
    [InlineData(20L << 30)]
    public void Estimate_StrongerPresetsPromiseSmallerArchives(long bytes)
    {
        SourceItem[] sources = [new("a", "belge.txt", false, bytes / 2), new("b", "program.exe", false, bytes / 2)];
        var system = new SystemResources(24, 64L << 30, 40L << 30);
        long Size(CompressionPreset preset) => CompressionEstimator.Estimate(sources, preset, system: system).EstimatedBytes;

        Assert.True(Size(CompressionPreset.Fast) > Size(CompressionPreset.Balanced));
        Assert.True(Size(CompressionPreset.Balanced) > Size(CompressionPreset.Maximum));
        Assert.True(Size(CompressionPreset.Maximum) > Size(CompressionPreset.Archive));
    }

    [Fact]
    public void ArchiveFilesGetTheirOwnIcon()
    {
        string Icon(string? archiveIcon) => (string)ShellRegistration.Build(@"C:\AfuZip\AfuZip.exe", null, archiveIcon)
            .First(w => w.Key.EndsWith(@"\DefaultIcon") && !w.Key.Contains("Applications")).Value;

        Assert.Equal(@"C:\AfuZip\Assets\Arsiv.ico", Icon(@"C:\AfuZip\Assets\Arsiv.ico"));
        Assert.Contains("AfuZip.exe", Icon(null));
    }

    /// <summary>Arayüzdeki parola penceresi gibi: doğru parolayı hatırlar, reddedileni unutup sıradakini yazar; null = "Vazgeç".</summary>
    private sealed class TypingUser(params string?[] answers) : IPasswordProvider
    {
        private string? _cached;
        private int _next;

        public int Rejections { get; private set; }

        public ValueTask<string?> GetPasswordAsync(string archivePath, CancellationToken ct = default) =>
            ValueTask.FromResult(_cached ??= answers[_next++]);

        public void OnPasswordRejected(string archivePath)
        {
            _cached = null;
            Rejections++;
        }

        public Task<T> RetryAsync<T>(Func<Task<T>> work, Func<T, bool>? nothingDone = null) =>
            PasswordRetry.RunAsync(() => Rejections, work, nothingDone);
    }
}
