using System.Collections.ObjectModel;
using AfuZip.App.Services;
using AfuZip.Core;
using AfuZip.Engine.SevenZip;
using AfuZip.Engine.Zpaq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AfuZip.App.ViewModels;

/// <summary>Pencere düzeyi: yerel dosya yöneticisi, sekmeler, son açılanlar, biten işlerin duyurulması.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly ArchiveOpener _opener;
    private readonly TaskQueue _queue;
    private readonly UiPasswordProvider _passwords;
    private readonly RecentArchives _recent;
    private readonly EngineRouter _router;
    private readonly SevenZipEngine _sevenZip;
    private readonly ZpaqEngine _zpaq;
    private readonly ShellActions _shellActions;

    private ArchiveTabViewModel? _selectedTab;
    private bool _isBusy;

    public MainViewModel(ArchiveOpener opener, TaskQueue queue, UiPasswordProvider passwords, RecentArchives recent,
        EngineRouter router, SevenZipEngine sevenZip, ZpaqEngine zpaq, ShellActions shellActions)
    {
        _router = router;
        _sevenZip = sevenZip;
        _zpaq = zpaq;
        _shellActions = shellActions;
        _opener = opener;
        _queue = queue;
        _passwords = passwords;
        _recent = recent;

        foreach (var item in recent.Load())
            Recent.Add(item);

        queue.TaskAdded += OnTaskAdded;
    }

    private readonly List<ArchiveTask> _created = [];

    private void OnTaskAdded(object? sender, ArchiveTask task)
    {
        // Süren iş ilerleme penceresinde görünür; biten iş burada kısa bir bildirimle duyurulur.
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ArchiveTask.State) || task.IsActive)
                return;
            _queue.RemoveFinished();
            if (task.State == ArchiveTaskState.Completed)
                Notice?.Invoke(task.StatusText, NoticeKind.Success, task.ResultPath);
            else if (task.State == ArchiveTaskState.Failed)
                Notice?.Invoke(task.StatusText, NoticeKind.Error, null);
        };
    }

    public DiskBrowserViewModel Disk { get; } = new();
    public ObservableCollection<ArchiveTabViewModel> Tabs { get; } = [];
    public ObservableCollection<RecentItem> Recent { get; } = [];

    public SevenZipEngine Engine => _sevenZip;
    public ZpaqEngine Zpaq => _zpaq;

    public ArchiveTabViewModel? SelectedTab
    {
        get => _selectedTab;
        set => SetProperty(ref _selectedTab, value);
    }

    /// <summary>Pencerenin altında kısa süre görünen bildirim (hata, biten iş, uyarı); son değer "Klasörü aç" düğmesinin yolu.</summary>
    public event Action<string, NoticeKind, string?>? Notice;

    private void Report(string message, NoticeKind kind) => Notice?.Invoke(message, kind, null);

    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public bool HasRecent => Recent.Count > 0;
    public bool HasNoRecent => Recent.Count == 0;
    public string RecentCountText => Recent.Count == 0 ? "" : $"{Recent.Count:N0} arşiv";

    /// <summary>Arşiv zaten açıksa o sekmeye geçer; değilse yeni sekmede açar.</summary>
    public async Task<ArchiveTabViewModel?> OpenAsync(string path)
    {
        var existing = Tabs.FirstOrDefault(t => string.Equals(t.ArchivePath, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            SelectedTab = existing;
            return existing;
        }

        IsBusy = true;
        var tab = new ArchiveTabViewModel(_opener, _queue, _passwords);
        tab.Notice += OnTabNotice;
        try
        {
            await tab.LoadAsync(path);
            Tabs.Add(tab);
            SelectedTab = tab;
            RememberRecent(path);
            return tab;
        }
        catch (ArchivePasswordException ex)
        {
            Report(ex.WasProvided ? "Parola yanlış; arşiv açılamadı." : "Parola girilmedi, arşiv açılmadı.",
                ex.WasProvided ? NoticeKind.Error : NoticeKind.Info);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error($"Arşiv açılamadı: {path}", ex);
            Report($"{Path.GetFileName(path)} açılamadı: {AppLog.Describe(ex)}", NoticeKind.Error);
        }
        finally
        {
            IsBusy = false;
        }

        // Sekme arayüzü oluşturulurken hata olduysa koleksiyonda yarım bir sekme kalmasın.
        Tabs.Remove(tab);
        tab.Notice -= OnTabNotice;
        await tab.DisposeAsync();
        return null;
    }

    private void OnTabNotice(string message, NoticeKind kind) => Notice?.Invoke(message, kind, null);

    public async Task CloseTabAsync(ArchiveTabViewModel tab)
    {
        tab.Notice -= OnTabNotice;
        Tabs.Remove(tab);
        if (SelectedTab == tab)
            SelectedTab = Tabs.LastOrDefault();
        await tab.DisposeAsync();
    }

    /// <summary>Yerel diskte seçili bir arşivi açmadan doğrudan çıkarır (WinRAR / 7-Zip gibi).</summary>
    public ShellJob ExtractArchiveDirect(string archivePath, bool toNewFolder, string? explicitDestination = null) =>
        _shellActions.Extract(archivePath, toNewFolder, explicitDestination);

    /// <summary>Yerel diskte seçili bir arşivi açmadan doğrudan test eder.</summary>
    public ShellJob TestArchiveDirect(string archivePath) =>
        _shellActions.Test(archivePath);

    // --- Oluşturma ---------------------------------------------------------------------------------

    /// <summary>Oluşturma diyaloğu ayarlardaki varsayılan sıkıştırmayla açılır.</summary>
    public CreateArchiveViewModel NewCreateArchive(IEnumerable<string> sources)
    {
        bool CanWrite(ArchiveFormat format, string method)
        {
            if (format == ArchiveFormat.Zpaq)
                return _zpaq.IsAvailable && method.Equals("ZPAQ", StringComparison.OrdinalIgnoreCase);
            if (_sevenZip.IsAvailable)
                return _sevenZip.CanWrite(format, method);
            return format switch
            {
                ArchiveFormat.Zip => method is "Deflate" or "Copy",
                ArchiveFormat.GZip => method == "Deflate",
                _ => format == ArchiveFormat.Tar,
            };
        }

        var viewModel = new CreateArchiveViewModel(sources, CanWrite, hasSevenZip: _sevenZip.IsAvailable, hasZpaq: _zpaq.IsAvailable);
        var preferred = viewModel.Presets.ToList()
            .FindIndex(p => string.Equals(p.Preset.Id, SettingsStore.Current.DefaultPreset, StringComparison.OrdinalIgnoreCase));
        if (preferred >= 0 && preferred != viewModel.SelectedPresetIndex)
            viewModel.SelectedPresetIndex = preferred;
        return viewModel;
    }

    /// <summary>Arşivi görev kuyruğunda oluşturur; ayarlarda isteniyorsa bitince yeni sekmede açar.</summary>
    public ShellJob CreateArchive(CreateRequest request)
    {
        var ui = SynchronizationContext.Current;
        var name = Path.GetFileName(request.ArchivePath);
        var created = _queue.Enqueue($"Sıkıştırma: {name}", async (task, ct) =>
        {
            var needed = Capability.Write | (request.Password is null ? Capability.None : Capability.Encrypt);
            var engine = _router.Resolve(request.Preset.Format, needed);
            await engine.CreateAsync(request, task, ct);

            // Ciltlere bölündüyse ilk cilt açılır (ad.7z.001).
            var first = request.VolumeSize is null ? request.ArchivePath : $"{request.ArchivePath}.001";
            var size = request.VolumeSize is null
                ? new FileInfo(first).Length
                : Directory.GetFiles(Path.GetDirectoryName(request.ArchivePath)!, Path.GetFileName(request.ArchivePath) + ".*")
                    .Where(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f),
                        $@"^{System.Text.RegularExpressions.Regex.Escape(Path.GetFileName(request.ArchivePath))}\.\d{{3}}$"))
                    .Sum(f => new FileInfo(f).Length);

            if (ui is not null)
                ui.Post(_ => Disk.Refresh(), null);
            if (SettingsStore.Current.OpenArchiveWhenCreated && ui is not null)
                ui.Post(_ => _ = OpenAsync(first), null);
            task.ResultPath = first;
            return $"{name} hazır: {ByteSize.Format(size)}.";
        });
        _created.Add(created);
        return new ShellJob { Task = created, Subject = name, Verb = "oluşturuldu", RevealPath = request.ArchivePath, Notify = false };
    }

    public async Task CloseAllAsync()
    {
        // Yalnızca bu pencerenin işleri durur; sağ tık menüsünden başlayan işler ilerleme penceresinde sürer.
        _queue.TaskAdded -= OnTaskAdded;
        foreach (var task in _created.Where(t => t.IsActive))
            task.Cancel();
        // Pencere kapanırken çağrılır: sekme koleksiyonu temizlenmez, kapanan pencerenin
        // görsel ağacıyla uğraşmak yerine yalnızca okuyucular ve geçici dosyalar bırakılır.
        await Task.WhenAll(Tabs.ToList().Select(tab => tab.DisposeAsync().AsTask()));
        try
        {
            // İptal edilen oluşturma yarım arşivini silsin diye kısa süre beklenir.
            await Task.WhenAll(_created.Select(t => t.Completion)).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
        }
    }

    public void ClearRecent()
    {
        _recent.Clear();
        Recent.Clear();
        NotifyRecentChanged();
    }

    private void RememberRecent(string path)
    {
        Recent.Clear();
        foreach (var item in _recent.Add(path))
            Recent.Add(item);
        NotifyRecentChanged();
    }

    private void NotifyRecentChanged()
    {
        OnPropertyChanged(nameof(HasRecent));
        OnPropertyChanged(nameof(HasNoRecent));
        OnPropertyChanged(nameof(RecentCountText));
    }
}
