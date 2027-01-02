using System.Collections.ObjectModel;
using AfuZip.App.Services;
using AfuZip.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace AfuZip.App.ViewModels;

/// <summary>Yerel dosya yöneticisindeki bir satır: "..", sürücü, klasör ya da dosya.</summary>
public sealed class DiskItem
{
    private DiskItem()
    {
        IsParent = true;
        IsFolder = true;
        Name = "..";
        FullPath = "";
        TypeText = "Üst klasör";
    }

    public DiskItem(string name, string fullPath, bool isFolder, bool isDrive, long size, DateTimeOffset? modified, string? customType = null)
    {
        Name = name;
        FullPath = fullPath;
        IsFolder = isFolder;
        IsDrive = isDrive;
        Size = size;
        Modified = modified;
        IsArchive = !isFolder && !isDrive && IsOpenableArchive(fullPath);
        TypeText = customType ?? (isFolder ? FileIcons.FolderType : FileIcons.TypeOf(name));
    }

    public static DiskItem ParentRow { get; } = new();

    public bool IsParent { get; }
    public bool IsDrive { get; }
    public bool IsFolder { get; }
    public bool IsFile => !IsFolder && !IsDrive && !IsParent;
    public bool IsArchive { get; }
    public string Name { get; }
    public string FullPath { get; }
    public long Size { get; }
    public DateTimeOffset? Modified { get; }

    public ImageSource? Icon => IsParent || IsFolder || IsDrive ? FileIcons.Folder : FileIcons.For(Name);
    public string SizeText => IsParent || (IsFolder && !IsDrive) ? "" : IsDrive ? (Size > 0 ? ByteSize.Format(Size) : "") : ByteSize.Format(Size);
    public string TypeText { get; }
    public string ModifiedText => Modified?.LocalDateTime.ToString("g") ?? "";
    public string ToolTip => IsParent ? "Üst klasöre çık (Backspace)" : FullPath;

    // Zip tabanlı belge/paket türleri çift tıklayınca kendi uygulamasıyla açılsın, arşiv olarak değil.
    private static readonly HashSet<string> ContainerDocuments = new(StringComparer.OrdinalIgnoreCase)
        { ".docx", ".xlsx", ".pptx", ".epub", ".apk", ".jar", ".nupkg", ".vsix" };

    public static bool IsOpenableArchive(string path) =>
        NestedArchive.IsFirstVolume(path) ||
        (FormatSniffer.FromExtension(path) != ArchiveFormat.Unknown && !ContainerDocuments.Contains(Path.GetExtension(path)));

    public override string ToString() => Name;
}

/// <summary>Sürücü ve hızlı erişim çubuğundaki konum seçeneği.</summary>
public sealed record QuickPlace(string Label, string Path, string Glyph)
{
    public override string ToString() => Label;
}

/// <summary>
/// WinRAR / 7-Zip tarzı yerel dosya yöneticisi görünüm modeli: bilgisayar klasörlerini ve sürücüleri gezer,
/// arşivlere çift tıklayınca açar, seçili dosya/klasörlerle tek tıkla sıkıştırma veya çıkarma başlatır.
/// </summary>
public sealed class DiskBrowserViewModel : ObservableObject
{
    private readonly Stack<string> _back = [];
    private readonly Stack<string> _forward = [];

    private string _currentPath = "";
    private string _addressText = "";
    private string _filterText = "";
    private string _status = "";
    private string _summary = "";
    private string _error = "";
    private SortColumn _sort = SortColumn.Name;
    private bool _descending;
    private IReadOnlyList<DiskItem> _allItems = [];
    private IReadOnlyList<DiskItem> _items = [];
    private IReadOnlyList<DiskItem> _selection = [];

    public DiskBrowserViewModel()
    {
        RefreshPlaces();
        var start = PickInitialFolder();
        LoadFolder(start, recordHistory: false);
    }

    public ObservableCollection<QuickPlace> Places { get; } = [];

    public string CurrentPath
    {
        get => _currentPath;
        private set
        {
            if (SetProperty(ref _currentPath, value))
            {
                OnPropertyChanged(nameof(CanGoUp));
                OnPropertyChanged(nameof(IsAtComputer));
                OnPropertyChanged(nameof(CurrentTitle));
            }
        }
    }

    public string CurrentTitle => string.IsNullOrEmpty(_currentPath)
        ? "Bu Bilgisayar"
        : Path.GetFileName(Path.TrimEndingDirectorySeparator(_currentPath)) is { Length: > 0 } name ? name : _currentPath;

    public string AddressText { get => _addressText; set => SetProperty(ref _addressText, value); }

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetProperty(ref _filterText, value))
                ApplyFilterAndSort();
        }
    }

    public IReadOnlyList<DiskItem> Items
    {
        get => _items;
        private set
        {
            if (SetProperty(ref _items, value))
            {
                OnPropertyChanged(nameof(IsListEmpty));
                OnPropertyChanged(nameof(EmptyText));
            }
        }
    }

    public bool IsListEmpty => Items.Count == 0 || (Items.Count == 1 && Items[0].IsParent);
    public string EmptyText => !string.IsNullOrWhiteSpace(_filterText)
        ? $"\"{_filterText.Trim()}\" bulunamadı"
        : string.IsNullOrEmpty(_error) ? "Bu klasör boş" : _error;

    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }
    public bool IsAtComputer => string.IsNullOrEmpty(_currentPath);
    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;
    public bool CanGoUp => !string.IsNullOrEmpty(_currentPath);

    public IReadOnlyList<DiskItem> Selection => _selection;
    public IReadOnlyList<string> SelectedPaths => [.. _selection.Where(i => !i.IsParent && !i.IsDrive).Select(i => i.FullPath)];
    public string? SelectedArchivePath => _selection.Count == 1 && _selection[0].IsArchive ? _selection[0].FullPath : null;
    public bool HasActionableSelection => _selection.Any(i => !i.IsParent && !i.IsDrive);
    public bool HasSingleArchiveSelected => SelectedArchivePath is not null;

    public string NameHeader => Header("Ad", SortColumn.Name);
    public string SizeHeader => Header("Boyut", SortColumn.Size);
    public string TypeHeader => Header("Tür", SortColumn.Type);
    public string ModifiedHeader => Header("Değiştirme tarihi", SortColumn.Modified);

    public event Action? SelectionStateChanged;

    public void RefreshPlaces()
    {
        Places.Clear();
        Places.Add(new("Bu Bilgisayar", "", "\uE7F4"));
        AddSpecial("Masaüstü", Environment.SpecialFolder.Desktop, "\uE8FC");
        AddSpecial("İndirilenler", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), "\uE896");
        AddSpecial("Belgeler", Environment.SpecialFolder.MyDocuments, "\uE8A5");
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady)
                    continue;
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? drive.Name.TrimEnd('\\')
                    : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
                Places.Add(new(label, drive.RootDirectory.FullName, "\uEDA2"));
            }
        }
        catch (IOException)
        {
        }

        void AddSpecial(string label, object folderOrPath, string glyph)
        {
            var path = folderOrPath is Environment.SpecialFolder sf ? Environment.GetFolderPath(sf) : (string)folderOrPath;
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                Places.Add(new(label, path, glyph));
        }
    }

    public void Navigate(string path)
    {
        var normalized = string.IsNullOrWhiteSpace(path) ? "" : Path.GetFullPath(path.Trim());
        if (normalized.Length > 0 && !Directory.Exists(normalized))
        {
            // Dosya yolu yazıldıysa üst klasörüne git.
            if (File.Exists(normalized) && Path.GetDirectoryName(normalized) is { } parent && Directory.Exists(parent))
                normalized = parent;
            else
                return;
        }
        if (string.Equals(normalized, _currentPath, StringComparison.OrdinalIgnoreCase))
        {
            Refresh();
            return;
        }
        LoadFolder(normalized, recordHistory: true);
    }

    public void Refresh() => LoadFolder(_currentPath, recordHistory: false);

    public void GoUp()
    {
        if (string.IsNullOrEmpty(_currentPath))
            return;
        var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(_currentPath))?.FullName ?? "";
        LoadFolder(parent, recordHistory: true);
    }

    public void GoBack()
    {
        if (!_back.TryPop(out var target))
            return;
        _forward.Push(_currentPath);
        LoadFolder(target, recordHistory: false);
        NotifyNav();
    }

    public void GoForward()
    {
        if (!_forward.TryPop(out var target))
            return;
        _back.Push(_currentPath);
        LoadFolder(target, recordHistory: false);
        NotifyNav();
    }

    public void SortBy(SortColumn column)
    {
        if (_sort == column)
        {
            _descending = !_descending;
        }
        else
        {
            _sort = column;
            _descending = column is SortColumn.Size or SortColumn.Modified;
        }
        ApplyFilterAndSort();
        foreach (var name in new[] { nameof(NameHeader), nameof(SizeHeader), nameof(TypeHeader), nameof(ModifiedHeader) })
            OnPropertyChanged(name);
    }

    public void Select(IReadOnlyList<DiskItem> selection)
    {
        _selection = selection;
        OnPropertyChanged(nameof(HasActionableSelection));
        OnPropertyChanged(nameof(HasSingleArchiveSelected));
        OnPropertyChanged(nameof(SelectedArchivePath));
        UpdateStatus();
        SelectionStateChanged?.Invoke();
    }

    private void LoadFolder(string path, bool recordHistory)
    {
        if (recordHistory)
        {
            _back.Push(_currentPath);
            _forward.Clear();
        }

        _error = "";
        CurrentPath = path;
        AddressText = string.IsNullOrEmpty(path) ? "Bu Bilgisayar" : path;
        if (_filterText.Length > 0)
        {
            _filterText = "";
            OnPropertyChanged(nameof(FilterText));
        }

        var loaded = new List<DiskItem>();
        if (string.IsNullOrEmpty(path))
        {
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady)
                        continue;
                    var name = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                        ? drive.Name.TrimEnd('\\')
                        : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
                    var type = $"{drive.DriveFormat} · {ByteSize.Format(drive.AvailableFreeSpace)} boş";
                    loaded.Add(new DiskItem(name, drive.RootDirectory.FullName, isFolder: true, isDrive: true,
                        drive.TotalSize, null, type));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _error = ex.Message;
            }
            Summary = $"{loaded.Count} sürücü";
        }
        else
        {
            try
            {
                var info = new DirectoryInfo(path);
                foreach (var dir in info.EnumerateDirectories())
                {
                    if ((dir.Attributes & FileAttributes.System) != 0 && (dir.Attributes & FileAttributes.Hidden) != 0)
                        continue;
                    loaded.Add(new DiskItem(dir.Name, dir.FullName, isFolder: true, isDrive: false, 0, dir.LastWriteTimeUtc));
                }
                foreach (var file in info.EnumerateFiles())
                {
                    if ((file.Attributes & FileAttributes.System) != 0 && (file.Attributes & FileAttributes.Hidden) != 0)
                        continue;
                    loaded.Add(new DiskItem(file.Name, file.FullName, isFolder: false, isDrive: false, file.Length, file.LastWriteTimeUtc));
                }
                SettingsStore.Update(s => s.LastFolder = path, notify: false);
                Summary = DriveSummary(path, loaded);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _error = $"Klasör okunamadı: {ex.Message}";
                Summary = "";
            }
        }

        _allItems = loaded;
        _selection = [];
        ApplyFilterAndSort();
        UpdateStatus();
        NotifyNav();
        SelectionStateChanged?.Invoke();
    }

    private void ApplyFilterAndSort()
    {
        IEnumerable<DiskItem> source = _allItems;
        var query = _filterText.Trim();
        if (query.Length > 0)
            source = source.Where(i => i.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));

        IOrderedEnumerable<DiskItem> ordered = source.OrderByDescending(i => i.IsFolder);
        ordered = (_sort, _descending) switch
        {
            (SortColumn.Size, false) => ordered.ThenBy(i => i.Size).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (SortColumn.Size, true) => ordered.ThenByDescending(i => i.Size).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (SortColumn.Type, false) => ordered.ThenBy(i => i.TypeText, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (SortColumn.Type, true) => ordered.ThenByDescending(i => i.TypeText, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (SortColumn.Modified, false) => ordered.ThenBy(i => i.Modified).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (SortColumn.Modified, true) => ordered.ThenByDescending(i => i.Modified).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (_, true) => ordered.ThenByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => ordered.ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };

        var result = new List<DiskItem>(_allItems.Count + 1);
        if (!string.IsNullOrEmpty(_currentPath))
            result.Add(DiskItem.ParentRow);
        result.AddRange(ordered);
        Items = result;
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var realSelection = _selection.Where(i => !i.IsParent).ToList();
        if (realSelection.Count > 0)
        {
            var files = realSelection.Where(i => i.IsFile).ToList();
            var bytes = files.Sum(f => f.Size);
            Status = bytes > 0
                ? $"{realSelection.Count:N0} öğe seçili · {ByteSize.Format(bytes)}"
                : $"{realSelection.Count:N0} öğe seçili";
            return;
        }
        var total = Items.Count - (Items.Count > 0 && Items[0].IsParent ? 1 : 0);
        var folders = Items.Count(i => i.IsFolder && !i.IsParent && !i.IsDrive);
        var fileCount = Items.Count(i => i.IsFile);
        Status = IsAtComputer
            ? $"{total:N0} sürücü"
            : $"{folders:N0} klasör, {fileCount:N0} dosya";
    }

    private static string DriveSummary(string path, IReadOnlyList<DiskItem> items)
    {
        var filesBytes = items.Where(i => i.IsFile).Sum(i => i.Size);
        var parts = new List<string>();
        if (filesBytes > 0)
            parts.Add($"Toplam {ByteSize.Format(filesBytes)}");
        try
        {
            var root = Path.GetPathRoot(path);
            if (!string.IsNullOrEmpty(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady)
                    parts.Add($"{drive.Name.TrimEnd('\\')} · {ByteSize.Format(drive.AvailableFreeSpace)} boş");
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
        }
        return string.Join("  ·  ", parts);
    }

    private static string PickInitialFolder()
    {
        var saved = SettingsStore.Current.LastFolder;
        if (!string.IsNullOrWhiteSpace(saved) && Directory.Exists(saved))
            return saved;
        foreach (var candidate in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                     Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                 })
        {
            if (!string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate))
                return candidate;
        }
        return "";
    }

    private void NotifyNav()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        OnPropertyChanged(nameof(CanGoUp));
    }

    private string Header(string label, SortColumn column) =>
        _sort == column ? $"{label} {(_descending ? "▼" : "▲")}" : label;
}
