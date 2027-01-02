using System.ComponentModel;
using AfuZip.App.Services;
using AfuZip.Core;
using AfuZip.Engine.SevenZip;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace AfuZip.App.ViewModels;

/// <summary>İlerleme penceresindeki bir iş: görev kuyruğundaki görev, ne yaptığı ve şu an hangi dosyada olduğu.</summary>
public sealed class ShellJob : ObservableObject
{
    private ArchiveTask _task = null!;

    public ArchiveTask Task
    {
        get => _task;
        internal set
        {
            _task = value;
            value.PropertyChanged += OnTaskChanged;
        }
    }

    /// <summary>Çıkarılan klasör veya oluşturulan arşiv; bitiş bildirimindeki "Klasörü aç" bunu gösterir.</summary>
    public string? RevealPath { get; internal set; }

    /// <summary>Bildirimde kullanılacak kısa ad (arşivin veya kaynakların adı).</summary>
    public string Subject { get; internal init; } = "";

    /// <summary>Bitince söylenecek: "çıkarıldı", "oluşturuldu".</summary>
    public string Verb { get; internal init; } = "";

    /// <summary>Bitince Windows bildirimi gösterilsin mi; ana pencereden başlayan işleri pencere kendisi duyurur.</summary>
    public bool Notify { get; internal init; } = true;

    /// <summary>"proje.7z çıkarılıyor"; bitince "proje.7z çıkarıldı".</summary>
    public string Headline => Task.State switch
    {
        ArchiveTaskState.Completed => $"{Subject} {Verb}",
        ArchiveTaskState.Failed => $"{Subject} tamamlanamadı",
        ArchiveTaskState.Canceled => $"{Subject} iptal edildi",
        _ => Subject + Task.Kind switch
        {
            ArchiveTaskKind.Extract => " çıkarılıyor",
            ArchiveTaskKind.Test => " test ediliyor",
            ArchiveTaskKind.Edit => " güncelleniyor",
            _ => " sıkıştırılıyor",
        },
    };

    /// <summary>Şu an işlenen dosya; iş bitince ya da adı henüz bilinmiyorsa boş.</summary>
    public string FilePath => Task.IsActive ? Task.CurrentItem ?? "" : "";
    public bool HasFile => FilePath.Length > 0;
    public string FileName => FilePath[(FilePath.LastIndexOfAny(['/', '\\']) + 1)..];
    public string FileFolder => FilePath[..^FileName.Length].TrimEnd('/', '\\');
    public ImageSource? FileIcon => FileName.Length == 0 ? null : FileIcons.For(FileName);

    public bool IsFailed => Task.State == ArchiveTaskState.Failed;
    public bool IsNotFailed => !IsFailed;
    public bool IsPaused => Task.State == ArchiveTaskState.Paused;
    public bool HasPercent => IsNotFailed && !Task.IsIndeterminate && !string.IsNullOrEmpty(Task.PercentText);

    private void OnTaskChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArchiveTask.CurrentItem) or nameof(ArchiveTask.State))
        {
            foreach (var name in new[] { nameof(FilePath), nameof(HasFile), nameof(FileName), nameof(FileFolder), nameof(FileIcon) })
                OnPropertyChanged(name);
        }
        if (e.PropertyName is nameof(ArchiveTask.PercentText) or nameof(ArchiveTask.IsIndeterminate) or nameof(ArchiveTask.State))
            OnPropertyChanged(nameof(HasPercent));
        if (e.PropertyName != nameof(ArchiveTask.State))
            return;
        foreach (var name in new[] { nameof(Headline), nameof(IsFailed), nameof(IsNotFailed), nameof(IsPaused) })
            OnPropertyChanged(name);
    }
}

/// <summary>Sağ tık komutlarının ve disk gezgini hızlı işlemlerinin işleri: arşivi çıkarır, test eder ya da sıkıştırır.</summary>
public sealed class ShellActions(ArchiveOpener opener, TaskQueue queue, UiPasswordProvider passwords, EngineRouter router,
    SevenZipEngine sevenZip, AfuZip.Engine.Zpaq.ZpaqEngine zpaq)
{
    public ShellJob Extract(string archivePath, bool toNewFolder, string? explicitDestination = null)
    {
        var name = Path.GetFileName(archivePath);
        var job = new ShellJob { Subject = name, Verb = "çıkarıldı" };
        job.Task = queue.Enqueue($"Çıkarma: {name}", async (task, ct) =>
        {
            await using var reader = await passwords.RetryAsync(() => opener.OpenAsync(archivePath, new OpenOptions(Passwords: passwords), ct));
            var baseDirectory = Path.GetDirectoryName(archivePath)!;
            var destination = explicitDestination is { Length: > 0 }
                ? explicitDestination
                : toNewFolder || SettingsStore.Current.ExtractHere == ExtractHereMode.AlwaysFolder
                    ? SmartExtract.FolderFor(name, baseDirectory)
                    : SmartExtract.ResolveDestination(name, reader.Entries, baseDirectory);

            var cleanable = explicitDestination is null && destination != baseDirectory ? destination : null;
            var result = await passwords.RetryAsync(
                () => SmartExtract.CleanUpOnFailureAsync(cleanable,
                    () => reader.ExtractAsync(null, new ExtractionOptions(destination) { Passwords = passwords }, task, ct)),
                nothingDone: r => r.Extracted == 0);
            // Tek kök klasör arşivin yanına çıktıysa klasörün kendisi gösterilir, üst klasör değil.
            job.RevealPath = destination == baseDirectory && SingleRoot(reader.Entries) is { } root
                ? Path.Combine(baseDirectory, SafePath.SanitizeSegment(root))
                : destination;

            if (result.Failed.Count > 0)
                throw new IOException($"{result} İlk hata: {result.Failed[0].EntryPath}: {result.Failed[0].Reason}");
            if (SettingsStore.Current.RevealAfterExtract)
                Notifications.Reveal(job.RevealPath);
            task.ResultPath = job.RevealPath;
            return result.Blocked.Count > 0
                ? $"{result} Engellenen: {result.Blocked[0].EntryPath} ({result.Blocked[0].Reason})"
                : result.ToString();
        }, ArchiveTaskKind.Extract);
        return job;
    }

    public ShellJob Test(string archivePath)
    {
        var name = Path.GetFileName(archivePath);
        var job = new ShellJob { Subject = name, Verb = "test edildi" };
        job.Task = queue.Enqueue($"Test: {name}", async (task, ct) =>
        {
            await using var reader = await passwords.RetryAsync(() => opener.OpenAsync(archivePath, new OpenOptions(Passwords: passwords), ct));
            var result = await passwords.RetryAsync(() => reader.TestAsync(null, task, ct), nothingDone: r => r.Tested == 0);
            if (!result.Success)
                throw new InvalidDataException($"{result} İlk hata: {result.Failed[0].EntryPath}: {result.Failed[0].Reason}");
            return result.ToString();
        }, ArchiveTaskKind.Test);
        return job;
    }

    public ShellJob Compress(IReadOnlyList<string> sources, string? presetId)
    {
        var preset = CompressionPreset.ForEngines(presetId, sevenZip.IsAvailable, sevenZip.HasZstd, zpaq.IsAvailable);
        var target = ArchiveNaming.Unique(ArchiveNaming.DefaultTarget(sources, ArchiveNaming.ExtensionFor(preset)));
        var name = Path.GetFileName(target);
        var job = new ShellJob { Subject = name, Verb = "oluşturuldu", RevealPath = target };
        job.Task = queue.Enqueue($"Sıkıştırma: {name}", async (task, ct) =>
        {
            var engine = router.Resolve(preset.Format, Capability.Write);
            await engine.CreateAsync(new CreateRequest(target, sources, preset), task, ct);
            task.ResultPath = target;
            return $"Arşiv hazır: {ByteSize.Format(new FileInfo(target).Length)}.";
        });
        return job;
    }

    private static string? SingleRoot(IEnumerable<ArchiveEntry> entries)
    {
        string? root = null;
        foreach (var entry in entries)
        {
            var top = entry.Path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(s => s != ".");
            if (top is null)
                continue;
            if (root is null)
                root = top;
            else if (!string.Equals(root, top, StringComparison.OrdinalIgnoreCase))
                return null;
        }
        return root;
    }
}
