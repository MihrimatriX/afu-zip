using System.Collections.ObjectModel;
using System.Diagnostics;
using AfuZip.App.Services;
using AfuZip.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AfuZip.App.ViewModels;

public enum ExtractScope
{
    All,
    Selection,
}

/// <summary>Pencerenin altında kısa süre görünen bildirimin türü: hata, uyarı, biten iş.</summary>
public enum NoticeKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>
/// Bir sekme: bir arşiv ve onun içinde açılmış iç içe arşivler (seviyeler). Her seviyenin kendi
/// klasör ağacı ve konumu vardır; breadcrumb seviyeleri ve klasörleri birlikte gösterir.
/// </summary>
public sealed class ArchiveTabViewModel(ArchiveOpener opener, TaskQueue tasks, UiPasswordProvider passwords)
    : ObservableObject, IAsyncDisposable
{
    // Çift tıklamayla doğrudan çalıştırılmayacak türler: önce çıkarılmaları gerekir.
    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".bat", ".cmd", ".com", ".scr", ".ps1", ".vbs", ".js", ".jse", ".wsf", ".lnk", ".hta", ".cpl", ".reg",
    };

    private readonly List<Level> _levels = [];
    private readonly List<ArchiveTask> _myTasks = [];
    private bool _disposed;
    private CancellationTokenSource? _searchCts;
    private SortColumn _sort = SortColumn.Name;
    private bool _descending;
    private IReadOnlyList<EntryItem> _selection = [];
    private IReadOnlyList<EntryItem> _items = [];
    private FolderRow? _selectedFolder;
    private IReadOnlyCollection<string>? _expandedBeforeReload;

    private readonly record struct Place(int Level, string Folder);
    private readonly Stack<Place> _back = [], _forward = [];

    private string _archiveInfo = "";
    private string _summary = "";
    private string _warning = "";
    private string _status = "";
    private string _searchText = "";
    private bool _isBusy;

    public string ArchivePath { get; private set; } = "";
    public string Title => Path.GetFileName(ArchivePath);

    /// <summary>Listedeki satırlar. Klasör değişince liste bütünüyle değişir: on binlerce dosyada tek tek eklemekten çok daha hızlı.</summary>
    public IReadOnlyList<EntryItem> Items
    {
        get => _items;
        private set
        {
            if (!SetProperty(ref _items, value))
                return;
            OnPropertyChanged(nameof(IsListEmpty));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    public ObservableCollection<BreadcrumbSegment> Breadcrumb { get; } = [];

    /// <summary>Klasör ağacının görünen satırları.</summary>
    public ObservableCollection<FolderRow>? Folders => HasArchive ? Current.Outline.Rows : null;

    /// <summary>Ağaçta seçili satır: her zaman listede açık olan klasör.</summary>
    public FolderRow? SelectedFolder { get => _selectedFolder; private set => SetProperty(ref _selectedFolder, value); }

    /// <summary>Üst klasöre ya da geriye gidilince, içinden çıkılan klasör listede seçilsin (Explorer gibi).</summary>
    public event Action<EntryItem>? ItemRevealed;

    /// <summary>Arşivin kökünde ".." ya da Yukarı seçildiğinde: arşivin bulunduğu yerel klasöre dön.</summary>
    public event Action? ExitArchiveRequested;

    private IReadOnlyList<(string Label, string Value)> _archiveInfoRows = [];
    private IReadOnlyList<string> _archiveWarnings = [];

    public string ArchiveInfo { get => _archiveInfo; private set => SetProperty(ref _archiveInfo, value); }
    public IReadOnlyList<(string Label, string Value)> ArchiveInfoRows { get => _archiveInfoRows; private set => SetProperty(ref _archiveInfoRows, value); }
    public IReadOnlyList<string> ArchiveWarnings { get => _archiveWarnings; private set => SetProperty(ref _archiveWarnings, value); }

    /// <summary>Durum çubuğunun solu: dosya sayısı, açılmış ve arşivdeki boyut. Teknik ayrıntı arşiv bilgisinde.</summary>
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }

    /// <summary>7-Zip'in açılış uyarısı (eksik cilt, yarım indirme): sekmenin üstünde kalıcı uyarı olarak gösterilir.</summary>
    public string Warning
    {
        get => _warning;
        private set
        {
            if (SetProperty(ref _warning, value))
                OnPropertyChanged(nameof(HasWarning));
        }
    }

    public bool HasWarning => _warning.Length > 0;

    /// <summary>Kullanıcının görmesi gereken bir sonuç (hata, uyarı).</summary>
    public event Action<string, NoticeKind>? Notice;

    private void Report(string message, NoticeKind kind = NoticeKind.Error)
    {
        Status = message;
        Notice?.Invoke(message, kind);
    }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
                _ = SearchAsync(value);
        }
    }

    public bool IsSearching => _searchText.Trim().Length > 0;

    /// <summary>Liste boşken ortada gösterilen açıklama (boş klasör ya da sonuçsuz arama).</summary>
    public bool IsListEmpty => HasArchive && (Items.Count == 0 || (Items.Count == 1 && Items[0].IsParent));
    public string EmptyText => IsSearching ? $"\"{_searchText.Trim()}\" bulunamadı" : "Bu klasör boş";
    public bool CanGoBack => _back.Count > 0 || (HasArchive && IsSearching);
    public bool CanGoForward => _forward.Count > 0;
    public bool CanGoUp => HasArchive;
    public bool HasSelection => _selection.Count > 0;

    /// <summary>Ana düğme ne yapacağını söyler: "Tümünü çıkar", "Seçileni çıkar", "3 öğeyi çıkar".</summary>
    public string ExtractLabel => _selection.Count switch
    {
        0 => "Tümünü çıkar",
        1 => "Seçileni çıkar",
        var many => $"{many:N0} öğeyi çıkar",
    };

    public string NameHeader => Header("Ad", SortColumn.Name);
    public string TypeHeader => Header("Tür", SortColumn.Type);
    public string SizeHeader => Header("Boyut", SortColumn.Size);
    public string PackedHeader => Header("Sıkıştırılmış", SortColumn.PackedSize);
    public string RatioHeader => Header("Oran", SortColumn.Ratio);
    public string MethodHeader => Header("Yöntem", SortColumn.Method);
    public string ModifiedHeader => Header("Değiştirme tarihi", SortColumn.Modified);

    private Level Current => _levels[^1];

    private OpenOptions OpenOptions => new(Passwords: passwords);

    public async Task LoadAsync(string path, CancellationToken ct = default)
    {
        ArchivePath = path;
        OnPropertyChanged(nameof(Title));
        var reader = await passwords.RetryAsync(() => opener.OpenAsync(path, OpenOptions, ct));
        Push(reader, reader.DisplayName);
    }

    // --- Gezinme ---------------------------------------------------------------------------------

    /// <summary>Kullanıcı bir klasöre gitti (liste, ağaç, adres çubuğu); "Geri" bulunduğu yere döner.</summary>
    public void Navigate(string folder)
    {
        if (!HasArchive || (folder == Current.Folder && !IsSearching))
            return;
        var from = Current.Folder;
        if (folder != from)
            Remember();
        Show(folder, from);
    }

    private void Remember()
    {
        _back.Push(new(_levels.Count, Current.Folder));
        _forward.Clear();
    }

    /// <param name="reveal">Listede seçilecek öğe: içinden çıkılan klasör ya da iç arşiv.</param>
    private void Show(string folder, string? reveal = null)
    {
        if (!Current.Tree.FolderExists(folder))
            folder = "";

        Current.Folder = folder;
        _searchCts?.Cancel();
        if (_searchText.Length > 0)
        {
            _searchText = "";
            OnPropertyChanged(nameof(SearchText));
        }
        RefreshItems();
        RebuildBreadcrumb();
        SelectedFolder = Current.Outline.Reveal(folder);
        NotifyPlace();

        var prefix = folder.Length == 0 ? "" : folder + "/";
        if (reveal is { Length: > 0 } && reveal.Length > prefix.Length && reveal.StartsWith(prefix, StringComparison.Ordinal) &&
            Items.FirstOrDefault(i => reveal == i.Path || (i.IsFolder && reveal.StartsWith(i.Path + "/", StringComparison.Ordinal))) is { } item)
            ItemRevealed?.Invoke(item);
    }

    private void NotifyPlace()
    {
        foreach (var name in new[] { nameof(CanGoBack), nameof(CanGoForward), nameof(CanGoUp), nameof(IsSearching) })
            OnPropertyChanged(name);
    }

    public async Task NavigateToSegmentAsync(BreadcrumbSegment segment)
    {
        if (_levels.Count - 1 == segment.Level)
        {
            Navigate(segment.Folder);
            return;
        }
        string? inner = null;
        while (_levels.Count - 1 > segment.Level)
            inner = await PopLevelAsync();
        Show(segment.Folder, inner);
    }

    public async Task GoUpAsync()
    {
        if (!HasArchive)
            return;
        if (Current.Folder.Length > 0)
            Navigate(ArchiveTree.Parent(Current.Folder));
        else if (_levels.Count > 1)
            await NavigateToSegmentAsync(new("", _levels.Count - 2, _levels[^2].Folder));
        else
            ExitArchiveRequested?.Invoke();
    }

    /// <summary>Aramadayken önce aramadan çıkar, sonra gezilen yerlere sırayla döner.</summary>
    public async Task GoBackAsync()
    {
        if (HasArchive && IsSearching)
            Show(Current.Folder);
        else
            await StepAsync(_back, _forward);
    }

    public Task GoForwardAsync() => StepAsync(_forward, _back);

    private async Task StepAsync(Stack<Place> from, Stack<Place> to)
    {
        if (!HasArchive || !from.TryPop(out var place))
            return;
        var reveal = Current.Folder;
        to.Push(new(_levels.Count, Current.Folder));
        while (_levels.Count > place.Level)
            reveal = await PopLevelAsync();
        Show(place.Folder, reveal);
    }

    /// <summary>Kapanan iç arşive geri dönülemez: oradaki yerler geçmişten silinir.</summary>
    private void ForgetClosedLevels()
    {
        foreach (var stack in new[] { _back, _forward })
        {
            var kept = stack.Where(p => p.Level <= _levels.Count).Reverse().ToList();
            stack.Clear();
            foreach (var place in kept)
                stack.Push(place);
        }
    }

    public void ToggleFolder(FolderRow row)
    {
        if (!HasArchive)
            return;
        if (!row.IsExpanded)
        {
            Current.Outline.Expand(row);
            return;
        }
        // Açık klasör kapatılanın içindeyse ağaçta görünmez kalmasın: kapatılan klasöre geçilir (Explorer gibi).
        if (Current.Folder.Length > row.Path.Length && (row.Path.Length == 0 || Current.Folder.StartsWith(row.Path + "/", StringComparison.Ordinal)))
            Navigate(row.Path);
        Current.Outline.Collapse(row);
    }

    public FolderRow? ParentOf(FolderRow row) => HasArchive ? Current.Outline.ParentOf(row) : null;

    public void SortBy(SortColumn column)
    {
        if (_sort == column)
        {
            _descending = !_descending;
        }
        else
        {
            _sort = column;
            _descending = column is SortColumn.Size or SortColumn.PackedSize or SortColumn.Modified;
        }

        if (IsSearching && HasArchive)
            _ = SearchAsync(_searchText);
        else
            RefreshItems();

        foreach (var name in new[] { nameof(NameHeader), nameof(TypeHeader), nameof(SizeHeader), nameof(PackedHeader), nameof(RatioHeader), nameof(MethodHeader), nameof(ModifiedHeader) })
            OnPropertyChanged(name);
    }

    /// <summary>Çift tıklama / Enter: üst klasöre çık, klasöre gir, iç arşivi aç ya da dosyayı varsayılan uygulamayla aç.</summary>
    public async Task ActivateAsync(EntryItem item)
    {
        if (item.IsParent)
        {
            await GoUpAsync();
            return;
        }
        if (item.IsFolder)
        {
            Navigate(item.Path.TrimEnd('/'));
            return;
        }
        if (item.Entry is not { } entry)
            return;

        if (item.IsArchive)
            await OpenNestedAsync(entry);
        else
            await OpenWithDefaultAppAsync(entry);
    }

    private async Task OpenNestedAsync(ArchiveEntry entry)
    {
        IsBusy = true;
        Status = $"Açılıyor: {entry.Name}";
        try
        {
            var inner = await passwords.RetryAsync(() => opener.OpenNestedAsync(Current.Reader, entry.Index, OpenOptions));
            Remember();
            Push(inner, entry.Name, entry.Path);
        }
        catch (ArchivePasswordException ex)
        {
            Report(ex.WasProvided ? "Parola yanlış." : "Parola girilmedi, arşiv açılmadı.", ex.WasProvided ? NoticeKind.Error : NoticeKind.Info);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Report($"İç arşiv açılamadı: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenWithDefaultAppAsync(ArchiveEntry entry)
    {
        if (ExecutableExtensions.Contains(Path.GetExtension(entry.Name)))
        {
            Report($"{entry.Name} bir program veya betik; güvenlik için doğrudan açılmaz. Önce çıkarın.", NoticeKind.Warning);
            return;
        }

        IsBusy = true;
        try
        {
            var dir = Path.Combine(TempFolders.OpenRoot, Guid.NewGuid().ToString("N"));
            var result = await passwords.RetryAsync(
                () => Current.Reader.ExtractAsync([entry.Index], new ExtractionOptions(dir) { Passwords = passwords }),
                nothingDone: r => r.Extracted == 0);
            if (result.Extracted != 1)
            {
                Report($"{entry.Name} açılamadı: {result.Failed.FirstOrDefault()?.Reason ?? result.Blocked.FirstOrDefault()?.Reason}");
                return;
            }
            var file = SafePath.ResolveTarget(dir, entry.Path);
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            if (CanEdit)
                WatchExternalEdit(entry.Path, file);
        }
        catch (ArchivePasswordException ex) when (!ex.WasProvided)
        {
            Report($"Parola girilmedi, {entry.Name} açılmadı.", NoticeKind.Info);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            Report($"{entry.Name} açılamadı: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // --- Seçim ------------------------------------------------------------------------------------

    public void Select(IReadOnlyList<EntryItem> selection)
    {
        _selection = [.. selection.Where(s => !s.IsParent)];
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ExtractLabel));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanRename));
        UpdateSelectionStatus();
    }

    // --- Görevler --------------------------------------------------------------------------------

    /// <summary>Sekmede açık bir arşiv var (düzenleme sırasında kısa süre, yeniden açma başarısızsa kalıcı olarak yok).</summary>
    public bool HasArchive => _levels.Count > 0;

    /// <summary>Arşivin yanına akıllı çıkarır: tek kök klasör varsa doğrudan, yoksa arşiv adıyla klasöre.</summary>
    public ShellJob? ExtractHere(ExtractScope scope)
    {
        if (!HasArchive)
            return null;
        var (indices, entries) = ResolveScope(scope);
        var baseDirectory = Path.GetDirectoryName(ArchivePath)!;
        var destination = SettingsStore.Current.ExtractHere == ExtractHereMode.AlwaysFolder
            ? SmartExtract.FolderFor(Current.Label, baseDirectory)
            : SmartExtract.ResolveDestination(Current.Label, entries, baseDirectory);
        return Extract(indices, destination, newFolder: destination != baseDirectory);
    }

    public ShellJob? ExtractTo(ExtractScope scope, string destination) =>
        HasArchive ? Extract(ResolveScope(scope).Indices, destination) : null;

    public ShellJob? Test()
    {
        if (!HasArchive)
            return null;
        var level = Current;
        var task = Track(tasks.Enqueue($"Test: {level.Label}", async (progress, ct) =>
        {
            var result = await WithTaskReaderAsync(level,
                reader => passwords.RetryAsync(() => reader.TestAsync(null, progress, ct), nothingDone: r => r.Tested == 0), ct);
            if (!result.Success)
                throw new InvalidDataException($"{result} İlk hata: {result.Failed[0].EntryPath}: {result.Failed[0].Reason}");
            return result.ToString();
        }, ArchiveTaskKind.Test));
        return new ShellJob { Task = task, Subject = level.Label, Verb = "test edildi", Notify = false };
    }

    /// <param name="newFolder">Hedef bu iş için açılan yeni bir klasör: hiçbir dosya çıkmazsa boş bırakılmaz, silinir.</param>
    private ShellJob Extract(IReadOnlyList<int>? indices, string destination, bool newFolder = false)
    {
        var level = Current;
        var title = $"Çıkarma: {level.Label}";
        // İndeksler değil yollar saklanır: görev sırada beklerken arşiv düzenlenirse (silme indeksleri kaydırır)
        // görev çalıştığı andaki dosyada doğru girdileri bulur.
        var paths = indices?.Select(i => level.Reader.Entries[i].Path).ToHashSet(StringComparer.Ordinal);
        var task = Track(tasks.Enqueue(title, async (progress, ct) =>
        {
            var options = new ExtractionOptions(destination) { Passwords = passwords };
            var result = await WithTaskReaderAsync(level, reader =>
            {
                IReadOnlyCollection<int>? current = paths is null
                    ? null
                    : [.. reader.Entries.Where(e => paths.Contains(e.Path)).Select(e => e.Index)];
                return passwords.RetryAsync(
                    () => SmartExtract.CleanUpOnFailureAsync(newFolder ? destination : null,
                        () => reader.ExtractAsync(current, options, progress, ct)),
                    nothingDone: r => r.Extracted == 0);
            }, ct);

            if (result.Failed.Count == 0 && SettingsStore.Current.RevealAfterExtract && Directory.Exists(destination))
                Notifications.Reveal(destination);

            progress.ResultPath = destination;
            var summary = result.ToString();
            if (result.Blocked.Count > 0)
                summary += $" Engellenen: {result.Blocked[0].EntryPath} ({result.Blocked[0].Reason})";
            // Bazı dosyalar çıkarılamadıysa görev başarısız sayılır: ilerleme penceresi açık kalır ve hatayı gösterir.
            if (result.Failed.Count > 0)
                throw new IOException($"{summary} İlk hata: {result.Failed[0].EntryPath}: {result.Failed[0].Reason}");
            return summary;
        }, ArchiveTaskKind.Extract));
        return new ShellJob { Task = task, Subject = level.Label, Verb = "çıkarıldı", RevealPath = destination, Notify = false };
    }

    /// <summary>
    /// En üst seviyedeki gerçek dosya için görevlere ayrı bir okuyucu açılır; böylece uzun bir çıkarma
    /// sürerken sekmede gezinme beklemez. İç içe arşivlerde mevcut okuyucu kullanılır.
    /// </summary>
    private async Task<T> WithTaskReaderAsync<T>(Level level, Func<IArchiveReader, Task<T>> work, CancellationToken ct)
    {
        if (!string.Equals(level.Reader.ArchivePath, ArchivePath, StringComparison.OrdinalIgnoreCase))
            return await work(level.Reader);

        await using var fresh = await passwords.RetryAsync(() => opener.OpenAsync(ArchivePath, OpenOptions, ct));
        return await work(fresh);
    }

    private (IReadOnlyList<int>? Indices, IEnumerable<ArchiveEntry> Entries) ResolveScope(ExtractScope scope)
    {
        if (scope == ExtractScope.All || _selection.Count == 0)
            return (null, Current.Reader.Entries);

        var indices = Current.Tree.CollectIndices(_selection.Select(s => s.Item));
        return (indices, indices.Select(i => Current.Reader.Entries[i]));
    }

    private ArchiveTask Track(ArchiveTask task)
    {
        _myTasks.Add(task);
        return task;
    }

    // --- Düzenleme (Faz 3) -----------------------------------------------------------------------

    /// <summary>
    /// Arşiv yerinde düzenlenebilir mi: 7-Zip motoru, yazılabilir biçim (7z, zip, tar, wim), en üst seviye
    /// (iç içe veya tar.xz gibi sarmalanmış değil), ciltsiz ve hatasız.
    /// </summary>
    public bool CanEdit =>
        _levels.Count == 1 &&
        Current.Reader is var reader &&
        string.Equals(reader.ArchivePath, ArchivePath, StringComparison.OrdinalIgnoreCase) &&
        reader.Format is ArchiveFormat.SevenZip or ArchiveFormat.Zip or ArchiveFormat.Tar or ArchiveFormat.Wim &&
        reader.Warnings.Count == 0 &&
        !System.Text.RegularExpressions.Regex.IsMatch(ArchivePath, @"\.\d{3}$") &&
        opener.Router.TryResolve(reader.Format, Capability.Update) is not null;

    public bool CanDelete => CanEdit && _selection.Count > 0;

    /// <summary>Eklenecek dosyalardan arşivin o anki klasöründe zaten bulunanlar (kullanıcıya sormak için).</summary>
    public async Task<IReadOnlyList<string>> FindAddConflictsAsync(IReadOnlyList<string> paths)
    {
        if (!HasArchive)
            return [];
        var entries = Current.Reader.Entries;
        var folder = Current.Folder;
        var sources = await Task.Run(() => SourceCollector.Collect(paths));
        return ArchiveUpdatePlanner.FindConflicts(entries, sources, folder);
    }
    public bool CanRename => CanEdit && _selection.Count == 1;

    public ShellJob DeleteSelection()
    {
        var paths = _selection.Select(s => s.Path).ToList();
        return Edit($"Silme: {paths.Count:N0} öğe", new ArchiveUpdate { Delete = paths },
            $"{paths.Count:N0} öğe arşivden silindi.");
    }

    public ShellJob Rename(EntryItem item, string newName) =>
        Edit($"Yeniden adlandırma: {item.Item.Name}",
            new ArchiveUpdate { Rename = new Dictionary<string, string> { [item.Path] = newName } },
            $"Yeni adı: {newName}");

    /// <summary>Diskten dosya veya klasörleri o anki klasöre ekler; aynı adlı dosyalarda ne yapılacağı <paramref name="onConflict"/>.</summary>
    public ShellJob Add(IReadOnlyList<string> paths, ConflictPolicy onConflict = ConflictPolicy.Replace)
    {
        var folder = Current.Folder;
        var where = folder.Length == 0 ? "arşive" : $"{folder} klasörüne";
        return Edit($"Ekleme: {paths.Count:N0} öğe",
            new ArchiveUpdate { Add = paths, AddToFolder = folder, OnConflict = onConflict },
            $"{paths.Count:N0} öğe {where} eklendi.");
    }

    /// <summary>
    /// Değişiklik geçici dosyaya yazılır; bittiğinde sekmenin okuyucuları kapatılır, yeni arşiv eskisinin yerine
    /// konur ve aynı klasörde yeniden açılır. Yazma yarıda kalırsa eski arşiv hiç değişmez.
    /// </summary>
    private ShellJob Edit(string title, ArchiveUpdate update, string done)
    {
        var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Düzenleme UI thread'inden başlatılmalı.");
        var engine = opener.Router.Resolve(Current.Reader.Format, Capability.Update);
        var path = ArchivePath;

        var task = Track(tasks.Enqueue(title, async (progress, ct) =>
        {
            using var pending = await passwords.RetryAsync(() => engine.PrepareUpdateAsync(path, update, OpenOptions, progress, ct));
            var folder = "";
            await OnUiAsync(ui, async () =>
            {
                folder = _levels.Count > 0 ? Current.Folder : "";
                _expandedBeforeReload = _levels.Count > 0 ? Current.Outline.Expanded : null;
                await CloseLevelsAsync();
            }, ct);
            try
            {
                pending.Commit();
            }
            finally
            {
                // Commit başarısız olsa da (dosya başka programda açık) sekme eski arşivle yeniden açılır.
                // Kapanış sırasında UI artık yanıt vermiyorsa beklenmez.
                await OnUiAsync(ui, () => ReloadAsync(folder), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
            }
            return done;
        }, ArchiveTaskKind.Edit));
        return new ShellJob { Task = task, Subject = Title, Verb = "güncellendi", Notify = false };
    }

    private async Task CloseLevelsAsync()
    {
        try
        {
            for (var i = _levels.Count - 1; i >= 0; i--)
                await _levels[i].Reader.DisposeAsync();
        }
        finally
        {
            // Biri kapanırken hata verse de sekme "arşiv yok" durumuna tutarlı geçer.
            _levels.Clear();
            Items = [];
            Breadcrumb.Clear();
            SelectedFolder = null;
            _selection = [];
            NotifyEditState();
        }
    }

    private async Task ReloadAsync(string folder)
    {
        if (_disposed)
            return; // düzenleme sürerken sekme kapatıldı
        try
        {
            await LoadAsync(ArchivePath);
            Show(folder);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Report($"Arşiv yeniden açılamadı: {ex.Message}");
        }
    }

    private void NotifyEditState()
    {
        OnPropertyChanged(nameof(HasArchive));
        OnPropertyChanged(nameof(Folders));
        NotifyPlace();
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanRename));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ExtractLabel));
    }

    /// <summary>Görev thread'inden UI thread'inde iş çalıştırıp bitmesini bekler.</summary>
    private static Task OnUiAsync(SynchronizationContext ui, Func<Task> action, CancellationToken ct)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(async _ =>
        {
            try
            {
                await action();
                done.SetResult();
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        }, null);
        // Uygulama kapanırken dağıtıcı gönderiyi düşürebilir; görev sonsuza dek beklemesin.
        return done.Task.WaitAsync(ct);
    }

    // --- Dışarı sürükleme -------------------------------------------------------------------------

    /// <summary>
    /// Explorer'a sürüklenen öğeler bırakıldığı anda geçici klasöre çıkarılır; Explorer dosyaları oradan kopyalar.
    /// Klasör yapısı korunur, sürüklenen en üst öğelerin yolları döner.
    /// </summary>
    public async Task<IReadOnlyList<string>> ExtractForDragAsync(IReadOnlyList<EntryItem> items, CancellationToken ct = default)
    {
        if (!HasArchive || items.Count == 0)
            return [];
        var level = Current;
        var dir = Path.Combine(TempFolders.DragRoot, Guid.NewGuid().ToString("N"));
        var indices = level.Tree.CollectIndices(items.Select(i => i.Item));
        var result = await level.Reader.ExtractAsync(indices, new ExtractionOptions(dir) { Passwords = passwords }, null, ct);
        if (result.Failed.Count > 0)
            Status = $"Sürüklenen {result.Failed.Count:N0} öğe çıkarılamadı: {result.Failed[0].Reason}";
        return [.. items.Select(i => SafePath.ResolveTarget(dir, i.Path.TrimEnd('/'))).Where(p => File.Exists(p) || Directory.Exists(p))];
    }

    // --- Dışarıda düzenleme ----------------------------------------------------------------------

    private readonly List<ExternalEdit> _edits = [];

    /// <summary>Varsayılan uygulamada açılıp kaydedilen, arşive henüz yazılmamış dosyalar.</summary>
    public bool HasPendingEdits => _edits.Any(e => e.IsPending);

    public string PendingEditsMessage => _edits.Where(e => e.IsPending).ToList() switch
    {
        [] => "",
        [var only] => $"\"{Path.GetFileName(only.EntryPath)}\" başka bir programda değiştirildi. Arşivdeki dosya güncellensin mi?",
        var many => $"{many.Count:N0} dosya başka programlarda değiştirildi. Arşivdekiler güncellensin mi?",
    };

    private void WatchExternalEdit(string entryPath, string file)
    {
        if (_edits.Any(e => string.Equals(e.FilePath, file, StringComparison.OrdinalIgnoreCase)))
            return;
        var ui = SynchronizationContext.Current;
        var edit = new ExternalEdit(entryPath, file);
        // Düzenleyiciler genelde geçici dosyaya yazıp yeniden adlandırır: Created/Renamed de izlenir.
        void OnChanged(object? sender, FileSystemEventArgs e) => ui?.Post(_ => _ = CheckExternalEditAsync(edit), null);
        edit.Watcher.Changed += OnChanged;
        edit.Watcher.Created += OnChanged;
        edit.Watcher.Renamed += (sender, e) => OnChanged(sender, e);
        _edits.Add(edit);
    }

    private async Task CheckExternalEditAsync(ExternalEdit edit)
    {
        if (edit.IsChecking || _disposed)
            return;
        edit.IsChecking = true;
        try
        {
            // Kaydetme birkaç olay üretir ve dosya bir süre kilitli kalır: durulmasını bekle.
            for (var attempt = 0; attempt < 10; attempt++)
            {
                await Task.Delay(700);
                if (edit.IsUnlockedAndChanged())
                {
                    edit.IsPending = true;
                    NotifyEdits();
                    return;
                }
            }
        }
        finally
        {
            edit.IsChecking = false;
        }
    }

    /// <summary>Değişen dosyalar arşivdeki yerlerine (aynı klasör, aynı ad) yazılır.</summary>
    public IReadOnlyList<ShellJob> ApplyExternalEdits()
    {
        if (!CanEdit)
        {
            Report("Arşiv şu an düzenlenemiyor (başka bir değişiklik sürüyor olabilir); biraz sonra tekrar deneyin.", NoticeKind.Warning);
            return [];
        }
        var jobs = new List<ShellJob>();
        var pending = _edits.Where(e => e.IsPending).ToList();
        foreach (var group in pending.GroupBy(e => ArchiveTree.Parent(e.EntryPath)))
        {
            var files = group.Select(e => e.FilePath).ToList();
            var names = string.Join(", ", group.Select(e => Path.GetFileName(e.EntryPath)));
            jobs.Add(Edit($"Güncelleme: {names}",
                new ArchiveUpdate { Add = files, AddToFolder = group.Key, OnConflict = ConflictPolicy.Replace },
                $"{names} arşivde güncellendi."));
        }
        foreach (var edit in pending)
            edit.Accept();
        NotifyEdits();
        return jobs;
    }

    public void DismissExternalEdits()
    {
        foreach (var edit in _edits.Where(e => e.IsPending))
            edit.Accept();
        NotifyEdits();
    }

    private void NotifyEdits()
    {
        OnPropertyChanged(nameof(HasPendingEdits));
        OnPropertyChanged(nameof(PendingEditsMessage));
    }

    private sealed class ExternalEdit : IDisposable
    {
        private DateTime _stamp;
        private long _length;

        public ExternalEdit(string entryPath, string filePath)
        {
            EntryPath = entryPath;
            FilePath = filePath;
            Accept();
            Watcher = new FileSystemWatcher(Path.GetDirectoryName(filePath)!, Path.GetFileName(filePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true,
            };
        }

        public string EntryPath { get; }
        public string FilePath { get; }
        public FileSystemWatcher Watcher { get; }
        public bool IsPending { get; set; }
        public bool IsChecking { get; set; }

        /// <summary>Şimdiki hali "bilinen" kabul edilir (yazıldı ya da yok sayıldı).</summary>
        public void Accept()
        {
            IsPending = false;
            var info = new FileInfo(FilePath);
            (_stamp, _length) = info.Exists ? (info.LastWriteTimeUtc, info.Length) : (default, -1);
        }

        public bool IsUnlockedAndChanged()
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists || (info.LastWriteTimeUtc == _stamp && info.Length == _length))
                return false;
            try
            {
                using var _ = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                return true;
            }
            catch (IOException)
            {
                return false; // hâlâ yazılıyor
            }
        }

        public void Dispose() => Watcher.Dispose();
    }

    // --- Arama -----------------------------------------------------------------------------------

    private async Task SearchAsync(string query)
    {
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        NotifyPlace();
        if (!HasArchive)
            return;

        if (query.Trim().Length == 0)
        {
            RefreshItems();
            RebuildBreadcrumb();
            return;
        }

        try
        {
            await Task.Delay(200, cts.Token); // yazarken her tuşta aramayalım
            var (tree, sort, descending) = (Current.Tree, _sort, _descending);
            var results = await Task.Run(() => tree.Search(query, sort, descending), cts.Token);
            if (cts.IsCancellationRequested)
                return;

            Items = results.Select(item => new EntryItem(item, showFullPath: true)).ToList();
            Status = results.Count == 0 ? $"\"{query}\" bulunamadı." : $"\"{query}\": {results.Count:N0} sonuç";
        }
        catch (OperationCanceledException)
        {
        }
    }

    // --- Yardımcılar -----------------------------------------------------------------------------

    /// <param name="entryPath">İç arşivin, içinden açıldığı arşivdeki yolu.</param>
    private void Push(IArchiveReader reader, string label, string? entryPath = null)
    {
        _levels.Add(new Level(reader, label, entryPath, _expandedBeforeReload));
        _expandedBeforeReload = null;
        NotifyEditState();
        UpdateArchiveMetadata(reader);
        Show("");
    }

    /// <returns>Kapanan iç arşivin, üstteki arşivdeki yolu.</returns>
    private async Task<string?> PopLevelAsync()
    {
        var top = _levels[^1];
        _levels.RemoveAt(_levels.Count - 1);
        ForgetClosedLevels();
        await top.Reader.DisposeAsync();
        NotifyEditState();
        UpdateArchiveMetadata(Current.Reader);
        return top.EntryPath;
    }

    private void UpdateArchiveMetadata(IArchiveReader reader)
    {
        ArchiveInfoRows = DescribeArchiveRows(reader);
        ArchiveWarnings = [.. reader.Warnings];
        ArchiveInfo = string.Join('\n', ArchiveInfoRows.Select(r => $"{r.Label}: {r.Value}")
            .Concat(ArchiveWarnings.Select(w => $"⚠ {w}")));
        Summary = Summarize(reader);
        Warning = reader.Warnings.FirstOrDefault() ?? "";
    }

    private void RefreshItems()
    {
        // Düzenleme sırasında arşiv kısa süre kapalı olabilir.
        if (HasArchive)
        {
            var list = new List<EntryItem> { EntryItem.ParentRow };
            list.AddRange(Current.Tree.Children(Current.Folder, _sort, _descending).Select(item => new EntryItem(item)));
            Items = list;
        }
        else
        {
            Items = [];
        }
        _selection = [];
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ExtractLabel));
        UpdateSelectionStatus();
    }

    private void RebuildBreadcrumb()
    {
        Breadcrumb.Clear();
        for (var level = 0; level < _levels.Count; level++)
        {
            Breadcrumb.Add(new BreadcrumbSegment(_levels[level].Label, level, ""));
            var folder = _levels[level].Folder;
            if (folder.Length == 0)
                continue;

            var path = "";
            foreach (var segment in folder.Split('/'))
            {
                path = path.Length == 0 ? segment : $"{path}/{segment}";
                Breadcrumb.Add(new BreadcrumbSegment(segment, level, path));
            }
        }
    }

    private void UpdateSelectionStatus()
    {
        if (_selection.Count == 0)
        {
            if (!IsSearching)
            {
                var count = Items.Count - (Items.Count > 0 && Items[0].IsParent ? 1 : 0);
                Status = $"{count:N0} öğe";
            }
            return;
        }
        var size = _selection.Sum(s => s.Item.Size);
        Status = $"{_selection.Count:N0} öğe seçili · {ByteSize.Format(size)}";
    }

    private string Header(string label, SortColumn column) =>
        _sort == column ? $"{label} {(_descending ? "▼" : "▲")}" : label;

    private static long? ArchiveSize(IArchiveReader reader)
    {
        try
        {
            return new FileInfo(reader.ArchivePath).Length;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string Summarize(IArchiveReader reader)
    {
        var files = reader.Entries.Where(e => !e.IsDirectory).ToList();
        var total = files.Sum(f => f.Size);
        var parts = new List<string> { $"{files.Count:N0} dosya", ByteSize.Format(total) };
        if (ArchiveSize(reader) is { } size && total > 0)
            // Çok küçük dosyalarda arşiv içerikten büyük olabilir; "%4386" bir şey anlatmaz.
            parts.Add($"arşivde {ByteSize.Format(size)}" + (size < total ? $" (%{100.0 * size / total:0})" : ""));
        if (files.Any(f => f.IsEncrypted))
            parts.Add("parolalı");
        return string.Join("  ·  ", parts);
    }

    /// <summary>"Arşiv bilgisi" düğmesi: teknik ayrıntıların tek yeri.</summary>
    private static IReadOnlyList<(string Label, string Value)> DescribeArchiveRows(IArchiveReader reader)
    {
        var files = reader.Entries.Where(e => !e.IsDirectory).ToList();
        var rows = new List<(string, string)> { ("Biçim", reader.FormatName) };
        // En çok kullanılan yöntem (7z'de "LZMA2:24" gibi sözlük boyutu da gelir).
        if (files.Where(f => !string.IsNullOrEmpty(f.Method)).GroupBy(f => f.Method).MaxBy(g => g.Count())?.Key is { } method)
            rows.Add(("Yöntem", method));
        rows.Add(("Tek blok (solid)", reader.IsSolid ? "Evet" : "Hayır"));
        rows.Add(("Parola", files.Any(f => f.IsEncrypted) ? "Var" : "Yok"));
        rows.Add(("Dosya sayısı", $"{files.Count:N0}"));
        rows.Add(("Açılmış boyut", ByteSize.Format(files.Sum(f => f.Size))));
        if (ArchiveSize(reader) is { } size)
            rows.Add(("Arşiv boyutu", ByteSize.Format(size)));
        rows.Add(("Açan motor", reader.EngineName));
        return rows;
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        foreach (var edit in _edits)
            edit.Dispose();
        _edits.Clear();
        _searchCts?.Cancel();

        // Bu sekmenin okuyucusunu kullanan görevler bitmeden okuyucu kapatılmamalı.
        foreach (var task in _myTasks.Where(t => t.IsActive))
            task.Cancel();
        try
        {
            await Task.WhenAll(_myTasks.Select(t => t.Completion)).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
        }

        for (var i = _levels.Count - 1; i >= 0; i--)
            await _levels[i].Reader.DisposeAsync();
        _levels.Clear();
    }

    private sealed class Level
    {
        public Level(IArchiveReader reader, string label, string? entryPath, IReadOnlyCollection<string>? expanded)
        {
            Reader = reader;
            Label = label;
            EntryPath = entryPath;
            Tree = new(reader.Entries) { TypeNameOf = FileIcons.TypeOf };
            Outline = new(Tree.Root, label, expanded);
        }

        public IArchiveReader Reader { get; }
        public ArchiveTree Tree { get; }
        public FolderOutline Outline { get; }
        public string Label { get; }
        public string? EntryPath { get; }
        public string Folder { get; set; } = "";
    }
}

internal static class TempFolders
{
    public static string OpenRoot => Path.Combine(Path.GetTempPath(), "AfuZip", "open");

    public static string DragRoot => Path.Combine(Path.GetTempPath(), "AfuZip", "drag");

    // 0.5 ve öncesinin önizleme önbelleği; artık kullanılmıyor, kalıntısı silinir.
    private static string LegacyPreviewRoot => Path.Combine(Path.GetTempPath(), "AfuZip", "preview");

    public static void CleanupStale(TimeSpan olderThan)
    {
        NestedArchive.CleanupStale(olderThan);
        try
        {
            if (Directory.Exists(LegacyPreviewRoot))
                Directory.Delete(LegacyPreviewRoot, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        foreach (var dir in new[] { OpenRoot, DragRoot }.Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories))
        {
            try
            {
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) > olderThan)
                    Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
