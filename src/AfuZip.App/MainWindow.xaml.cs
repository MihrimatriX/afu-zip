using System.Collections.Specialized;
using System.ComponentModel;
using System.Reflection;
using AfuZip.App.Services;
using AfuZip.App.ViewModels;
using AfuZip.App.Views;
using AfuZip.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace AfuZip.App;

/// <summary>
/// WinRAR / 7-Zip tarzı ana pencere: üstte sekmeler, klasik menü çubuğu, belirgin araç çubuğu;
/// içerikte yerel dosya yöneticisi (<see cref="DiskBrowserView"/>) ve açık arşiv sekmeleri (<see cref="ArchiveView"/>).
/// </summary>
public sealed partial class MainWindow : Window
{
    private const string SettingsTag = "settings";

    private readonly Dictionary<object, FrameworkElement> _views = [];
    private readonly DiskBrowserView _diskView;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _toastTimer;
    private readonly WindowPlacement _placement;
    private object? _activeKey;
    private bool _syncingSelection;

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        _diskView = new DiskBrowserView(viewModel.Disk);
        _diskView.ArchiveOpenRequested += async path => await ViewModel.OpenAsync(path);
        _diskView.CompressRequested += async paths => await ShowCreateDialogAsync(paths);
        _diskView.ExtractHereRequested += path => App.ShowJob(ViewModel.ExtractArchiveDirect(path, toNewFolder: false));
        _diskView.ExtractToRequested += async path => await ExtractDiskArchiveToAsync(path);
        _diskView.TestRequested += path => App.ShowJob(ViewModel.TestArchiveDirect(path));
        ViewHost.Children.Insert(0, _diskView);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleArea);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        AppIcon.Apply(AppWindow);
        if (AppIcon.SmallPngPath is { } png)
            TitleIcon.Source = new BitmapImage(new Uri(png));
        _placement = new WindowPlacement(this);
        ShellSuggestion.IsOpen = !ShellIntegration.IsRegistered && !SettingsStore.Current.HideShellSuggestion;
        EngineWarning.IsOpen = !ViewModel.Engine.IsAvailable;
        Root.KeyboardAccelerators.Add(Accelerator(VirtualKeyModifiers.Control, (VirtualKey)188, OpenSettings)); // Ctrl+,

        WindowTheme.Apply(this);
        SyncMenuSettings();
        RebuildRecentMenu();
        SettingsStore.Changed += OnSettingsChanged;
        ViewModel.Disk.SelectionStateChanged += UpdateToolbarState;
        ViewModel.Recent.CollectionChanged += (_, _) => RebuildRecentMenu();

        Root.Loaded += (_, _) =>
        {
            FollowWindow();
            Root.XamlRoot.Changed += (_, _) => FollowWindow();
            _diskView.FocusList();
        };
        Root.SizeChanged += (_, _) => FollowWindow();
        TitleArea.SizeChanged += (_, _) => UpdateTitleRegions();
        Tabs.SizeChanged += (_, _) => UpdateTitleRegions();
        AfterTabs.SizeChanged += (_, _) => UpdateTitleRegions();

        _toastTimer = DispatcherQueue.CreateTimer();
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => Toast.IsOpen = false;
        ViewModel.Notice += ShowToast;

        ViewModel.Tabs.CollectionChanged += OnTabsChanged;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedTab))
                SyncSelectedTab();
        };
        Closed += async (_, _) =>
        {
            SettingsStore.Changed -= OnSettingsChanged;
            ViewModel.Disk.SelectionStateChanged -= UpdateToolbarState;
            ViewModel.Notice -= ShowToast;
            _toastTimer.Stop();
            ViewModel.Tabs.CollectionChanged -= OnTabsChanged;
            foreach (var view in _views.Values.OfType<ArchiveView>())
                view.Close();
            await ViewModel.CloseAllAsync();
        };
        ShowView(null);
    }

    public MainViewModel ViewModel { get; }

    public nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    private ArchiveView? ActiveArchiveView => _activeKey is ArchiveTabViewModel tab && _views.TryGetValue(tab, out var v) ? v as ArchiveView : null;
    private bool IsInDiskBrowser => _activeKey is null;
    private bool IsInSettings => Equals(_activeKey, SettingsTag);

    /// <summary>İlk gösterim: son kapatıldığı yerde ve boyda.</summary>
    public void Open() => _placement.Show();

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
    }

    private void OnSettingsChanged()
    {
        WindowTheme.Apply(this);
        SyncMenuSettings();
        _diskView.ApplyLayout();
    }

    private void SyncMenuSettings()
    {
        var s = SettingsStore.Current;
        MenuTreeToggle.IsChecked = s.ShowFolderTree;
        MenuCompactToggle.IsChecked = s.Density == UiDensity.Compact;
        ColModifiedToggle.IsChecked = s.ShowModifiedColumn;
        ColTypeToggle.IsChecked = s.ShowTypeColumn;
        ColPackedToggle.IsChecked = s.ShowPackedColumn;
        ColRatioToggle.IsChecked = s.ShowRatioColumn;
        ColMethodToggle.IsChecked = s.ShowMethodColumn;
    }

    private void RebuildRecentMenu()
    {
        RecentSubMenu.Items.Clear();
        if (ViewModel.Recent.Count == 0)
        {
            RecentSubMenu.Items.Add(new MenuFlyoutItem { Text = "Henüz açılan arşiv yok", IsEnabled = false });
            return;
        }
        foreach (var item in ViewModel.Recent)
        {
            var path = item.Path;
            var entry = new MenuFlyoutItem { Text = $"{item.Name}  —  {item.Folder}" };
            entry.Click += async (_, _) => await ViewModel.OpenAsync(path);
            RecentSubMenu.Items.Add(entry);
        }
        RecentSubMenu.Items.Add(new MenuFlyoutSeparator());
        var clear = new MenuFlyoutItem { Text = "Listeyi temizle" };
        clear.Click += (_, _) => ViewModel.ClearRecent();
        RecentSubMenu.Items.Add(clear);
    }

    private void UpdateToolbarState()
    {
        ActionToolbar.Visibility = IsInSettings ? Visibility.Collapsed : Visibility.Visible;
        FilesHomeButton.Visibility = ActiveArchiveView is not null ? Visibility.Visible : Visibility.Collapsed;

        if (ActiveArchiveView is { } archiveView)
        {
            var vm = archiveView.ViewModel;
            AddActionButton.IsEnabled = true;
            ExtractActionButton.IsEnabled = vm.HasArchive;
            ExtractMenuActionButton.IsEnabled = vm.HasArchive;
            TestActionButton.IsEnabled = vm.HasArchive;
            DeleteActionButton.IsEnabled = vm.CanDelete;
            InfoActionButton.IsEnabled = vm.HasArchive;
            RefreshActionButton.IsEnabled = false;

            MenuArchiveAddFilesItem.IsEnabled = vm.CanEdit;
            MenuArchiveAddFolderItem.IsEnabled = vm.CanEdit;
            MenuRenameItem.IsEnabled = vm.CanRename;
            MenuDeleteItem.IsEnabled = vm.CanDelete;
            MenuExtractHereItem.IsEnabled = vm.HasArchive;
            MenuExtractToItem.IsEnabled = vm.HasArchive;
            MenuTestItem.IsEnabled = vm.HasArchive;
            MenuInfoItem.IsEnabled = vm.HasArchive;
            return;
        }

        if (IsInDiskBrowser)
        {
            var disk = ViewModel.Disk;
            AddActionButton.IsEnabled = true;
            ExtractActionButton.IsEnabled = disk.HasSingleArchiveSelected;
            ExtractMenuActionButton.IsEnabled = disk.HasSingleArchiveSelected;
            TestActionButton.IsEnabled = disk.HasSingleArchiveSelected;
            DeleteActionButton.IsEnabled = disk.HasActionableSelection;
            InfoActionButton.IsEnabled = true;
            RefreshActionButton.IsEnabled = true;

            MenuArchiveAddFilesItem.IsEnabled = false;
            MenuArchiveAddFolderItem.IsEnabled = false;
            MenuRenameItem.IsEnabled = false;
            MenuDeleteItem.IsEnabled = disk.HasActionableSelection;
            MenuExtractHereItem.IsEnabled = disk.HasSingleArchiveSelected;
            MenuExtractToItem.IsEnabled = disk.HasSingleArchiveSelected;
            MenuTestItem.IsEnabled = disk.HasSingleArchiveSelected;
            MenuInfoItem.IsEnabled = true;
            return;
        }

        MenuArchiveAddFilesItem.IsEnabled = false;
        MenuArchiveAddFolderItem.IsEnabled = false;
        MenuRenameItem.IsEnabled = false;
        MenuDeleteItem.IsEnabled = false;
        MenuExtractHereItem.IsEnabled = false;
        MenuExtractToItem.IsEnabled = false;
        MenuTestItem.IsEnabled = false;
        MenuInfoItem.IsEnabled = false;
    }

    // --- Bildirimler ------------------------------------------------------------------------------

    private void ShowToast(string message, NoticeKind kind, string? revealPath = null)
    {
        ToastAction.Tag = revealPath;
        ToastAction.Content = Directory.Exists(revealPath) ? "Klasörü aç" : "Dosyayı göster";
        ToastAction.Visibility = revealPath is null ? Visibility.Collapsed : Visibility.Visible;
        Toast.Severity = kind switch
        {
            NoticeKind.Success => InfoBarSeverity.Success,
            NoticeKind.Warning => InfoBarSeverity.Warning,
            NoticeKind.Error => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational,
        };
        Toast.Message = message;
        Toast.IsOpen = true;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(kind is NoticeKind.Error or NoticeKind.Warning ? 9 : revealPath is null ? 4 : 7);
        _toastTimer.Start();
    }

    private void OnToastAction(object sender, RoutedEventArgs e)
    {
        if (ToastAction.Tag is string path)
            Notifications.Reveal(path);
        Toast.IsOpen = false;
    }

    // --- Başlık çubuğu ve pencere bölgeleri -------------------------------------------------------

    private void FollowWindow()
    {
        var scale = Root.XamlRoot?.RasterizationScale ?? 1;
        FileIcons.Scale = scale;
        TitleArea.Padding = new Thickness(0, 0, AppWindow.TitleBar.RightInset / scale, 0);
        _placement.ApplyMinimum();
        UpdateTitleRegions();
    }

    private void UpdateTitleRegions()
    {
        if (Root.XamlRoot is not { } xamlRoot)
            return;
        var clickable = new List<Windows.Graphics.RectInt32> { Area(SettingsButton, SettingsButton.ActualWidth) };
        if (Tabs.TabItems.Count > 0)
            clickable.Add(Area(Tabs, AfterTabs.TransformToVisual(Tabs).TransformPoint(default).X));
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id)
            .SetRegionRects(NonClientRegionKind.Passthrough, [.. clickable]);

        Windows.Graphics.RectInt32 Area(FrameworkElement element, double width)
        {
            var scale = xamlRoot.RasterizationScale;
            var origin = element.TransformToVisual(null).TransformPoint(default);
            return new((int)Math.Round(origin.X * scale), (int)Math.Round(origin.Y * scale),
                (int)Math.Round(Math.Max(0, width) * scale), (int)Math.Round(element.ActualHeight * scale));
        }
    }

    // --- Sekmeler ve görünümler -------------------------------------------------------------------

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (ArchiveTabViewModel tab in e.OldItems)
            {
                tab.PropertyChanged -= OnArchiveTabPropertyChanged;
                RemoveTab(tab);
            }
        }

        if (e.NewItems is not null)
        {
            foreach (ArchiveTabViewModel tab in e.NewItems)
            {
                var item = new TabViewItem
                {
                    Tag = tab,
                    Header = tab.Title,
                    IconSource = new ImageIconSource { ImageSource = new BitmapImage(new Uri("ms-appx:///Assets/Arsiv-kucuk.png")) },
                };
                ToolTipService.SetToolTip(item, tab.ArchivePath);
                tab.PropertyChanged += OnArchiveTabPropertyChanged;
                tab.ExitArchiveRequested += () => ReturnFromArchiveToDisk(tab);
                AddView(tab, new ArchiveView(tab, () => Handle));
                Tabs.TabItems.Add(item);
            }
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var item in Tabs.TabItems.OfType<TabViewItem>().Where(t => t.Tag is ArchiveTabViewModel).ToList())
                RemoveTab((ArchiveTabViewModel)item.Tag);
        }

        SyncSelectedTab();
    }

    private void OnArchiveTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == _activeKey && e.PropertyName is nameof(ArchiveTabViewModel.HasArchive) or nameof(ArchiveTabViewModel.CanEdit)
                or nameof(ArchiveTabViewModel.CanDelete) or nameof(ArchiveTabViewModel.CanRename) or nameof(ArchiveTabViewModel.HasSelection))
            UpdateToolbarState();
    }

    /// <summary>Arşivin kökünde ".." seçildiğinde arşivin bulunduğu yerel klasöre döner (WinRAR / 7-Zip gibi).</summary>
    private async void ReturnFromArchiveToDisk(ArchiveTabViewModel tab)
    {
        var folder = Path.GetDirectoryName(tab.ArchivePath);
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            ViewModel.Disk.Navigate(folder);
        await ViewModel.CloseTabAsync(tab);
        if (Tabs.TabItems.Count > 0)
        {
            ViewModel.SelectedTab = null;
            Tabs.SelectedItem = null;
            ShowView(null);
        }
        _diskView.FocusList();
    }

    private void AddView(object key, FrameworkElement view)
    {
        view.Visibility = Visibility.Collapsed;
        _views[key] = view;
        ViewHost.Children.Insert(ViewHost.Children.IndexOf(_diskView) + 1, view);
    }

    private void RemoveTab(object key)
    {
        if (Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => Equals(t.Tag, key)) is { } item)
            Tabs.TabItems.Remove(item);
        if (_views.Remove(key, out var view))
        {
            (view as ArchiveView)?.Close();
            ViewHost.Children.Remove(view);
        }
        if (Tabs.TabItems.Count == 0)
            ShowView(null);
    }

    private void ShowView(object? key)
    {
        _activeKey = key;
        foreach (var (viewKey, view) in _views)
            view.Visibility = Equals(viewKey, key) ? Visibility.Visible : Visibility.Collapsed;
        _diskView.Visibility = key is null ? Visibility.Visible : Visibility.Collapsed;
        TitleName.Visibility = Tabs.TabItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Tabs.IsAddTabButtonVisible = Tabs.TabItems.Count > 0;
        UpdateToolbarState();
    }

    private void SyncSelectedTab()
    {
        if (ViewModel.SelectedTab is not { } selected)
        {
            if (Tabs.TabItems.Count == 0)
                ShowView(null);
            return;
        }
        var item = Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => t.Tag == selected);
        if (item is null)
            return;
        ShowView(selected);
        if (ReferenceEquals(Tabs.SelectedItem, item))
            return;
        _syncingSelection = true;
        Tabs.SelectedItem = item;
        _syncingSelection = false;
    }

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
            return;
        switch (Tabs.SelectedItem)
        {
            case TabViewItem { Tag: ArchiveTabViewModel tab }:
                ViewModel.SelectedTab = tab;
                ShowView(tab);
                break;
            case TabViewItem { Tag: SettingsTag }:
                ViewModel.SelectedTab = null;
                ShowView(SettingsTag);
                break;
            default:
                ShowView(null);
                break;
        }
    }

    private async void OnTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args) => await CloseTabAsync(args.Tab);

    private async Task CloseTabAsync(TabViewItem? item)
    {
        switch (item?.Tag)
        {
            case ArchiveTabViewModel tab:
                await ViewModel.CloseTabAsync(tab);
                break;
            case SettingsTag:
                RemoveTab(SettingsTag);
                break;
        }
    }

    private void OnAddTabClick(TabView sender, object args) => SwitchToDiskBrowser();

    private void OnGoDiskBrowserClick(object sender, RoutedEventArgs e) => SwitchToDiskBrowser();

    private void SwitchToDiskBrowser()
    {
        ViewModel.SelectedTab = null;
        Tabs.SelectedItem = null;
        ShowView(null);
        _diskView.FocusList();
    }

    private async void OnCloseTabAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await CloseTabAsync(Tabs.SelectedItem as TabViewItem);
    }

    // --- Ana araç çubuğu ve menü eylemleri --------------------------------------------------------

    private async void OnAddToolbarClick(object sender, RoutedEventArgs e) => await RunAddActionAsync();
    private async void OnAddActionAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; await RunAddActionAsync(); }

    private async Task RunAddActionAsync()
    {
        if (ActiveArchiveView is { } archiveView && archiveView.ViewModel.CanEdit)
        {
            await archiveView.AddFilesAsync();
            return;
        }
        var selected = IsInDiskBrowser ? ViewModel.Disk.SelectedPaths : [];
        await ShowCreateDialogAsync(selected);
    }

    private void OnExtractToolbarClick(object sender, RoutedEventArgs e)
    {
        if (ActiveArchiveView is { } archiveView)
            archiveView.ExtractHere();
        else if (IsInDiskBrowser && ViewModel.Disk.SelectedArchivePath is { } path)
            App.ShowJob(ViewModel.ExtractArchiveDirect(path, toNewFolder: false));
    }

    private async void OnExtractToClick(object sender, RoutedEventArgs e) => await RunExtractToAsync();
    private async void OnExtractToAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; await RunExtractToAsync(); }

    private async Task RunExtractToAsync()
    {
        if (ActiveArchiveView is { } archiveView)
            await archiveView.ExtractToAsync();
        else if (IsInDiskBrowser && ViewModel.Disk.SelectedArchivePath is { } path)
            await ExtractDiskArchiveToAsync(path);
    }

    private async Task ExtractDiskArchiveToAsync(string archivePath)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        picker.FileTypeFilter.Add("*");
        if (await picker.PickSingleFolderAsync() is { } folder)
            App.ShowJob(ViewModel.ExtractArchiveDirect(archivePath, toNewFolder: false, explicitDestination: folder.Path));
    }

    private void OnExtractMenuOpening(object? sender, object e)
    {
        var showAll = ActiveArchiveView is { } av && av.ViewModel.HasSelection;
        FlyoutExtractAllSep.Visibility = FlyoutExtractAllHere.Visibility = FlyoutExtractAllTo.Visibility =
            showAll ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnExtractAllHereClick(object sender, RoutedEventArgs e) => ActiveArchiveView?.ExtractAllHere();
    private async void OnExtractAllToClick(object sender, RoutedEventArgs e) { if (ActiveArchiveView is { } av) await av.ExtractAllToAsync(); }

    private void OnTestToolbarClick(object sender, RoutedEventArgs e) => RunTestAction();
    private void OnTestAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; RunTestAction(); }

    private void RunTestAction()
    {
        if (ActiveArchiveView is { } archiveView)
            archiveView.TestArchive();
        else if (IsInDiskBrowser && ViewModel.Disk.SelectedArchivePath is { } path)
            App.ShowJob(ViewModel.TestArchiveDirect(path));
    }

    private async void OnDeleteToolbarClick(object sender, RoutedEventArgs e)
    {
        if (ActiveArchiveView is { } archiveView && archiveView.ViewModel.CanDelete)
            await archiveView.DeleteSelectedAsync();
        else if (IsInDiskBrowser && ViewModel.Disk.HasActionableSelection)
            await _diskView.DeleteSelectedAsync();
    }

    private async void OnInfoToolbarClick(object sender, RoutedEventArgs e)
    {
        if (ActiveArchiveView is { } archiveView)
            archiveView.ShowInfo(InfoActionButton);
        else if (IsInDiskBrowser)
            await _diskView.ShowPropertiesAsync();
    }

    private void OnRefreshToolbarClick(object sender, RoutedEventArgs e)
    {
        if (IsInDiskBrowser)
        {
            ViewModel.Disk.RefreshPlaces();
            ViewModel.Disk.Refresh();
        }
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        if (ActiveArchiveView is { } av) av.SelectAll();
        else if (IsInDiskBrowser) _diskView.SelectAll();
    }

    private void OnInvertSelectionClick(object sender, RoutedEventArgs e)
    {
        if (ActiveArchiveView is { } av) av.InvertSelection();
        else if (IsInDiskBrowser) _diskView.InvertSelection();
    }

    private async void OnRenameClick(object sender, RoutedEventArgs e)
    {
        if (ActiveArchiveView is { } av)
            await av.RenameSelectedAsync();
    }

    private async void OnArchiveAddFilesClick(object sender, RoutedEventArgs e) { if (ActiveArchiveView is { } av) await av.AddFilesAsync(); }
    private async void OnArchiveAddFolderClick(object sender, RoutedEventArgs e) { if (ActiveArchiveView is { } av) await av.AddFolderAsync(); }

    private void OnMenuTreeToggle(object sender, RoutedEventArgs e) =>
        SettingsStore.Update(x => x.ShowFolderTree = MenuTreeToggle.IsChecked);

    private void OnToggleTreeAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SettingsStore.Update(x => x.ShowFolderTree = !x.ShowFolderTree);
    }

    private void OnMenuCompactToggle(object sender, RoutedEventArgs e) =>
        SettingsStore.Update(x => x.Density = MenuCompactToggle.IsChecked ? UiDensity.Compact : UiDensity.Normal);

    private void OnColumnMenuToggle(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleMenuFlyoutItem { Tag: string tag } item)
            return;
        SettingsStore.Update(s =>
        {
            switch (tag)
            {
                case "Modified": s.ShowModifiedColumn = item.IsChecked; break;
                case "Type": s.ShowTypeColumn = item.IsChecked; break;
                case "Packed": s.ShowPackedColumn = item.IsChecked; break;
                case "Ratio": s.ShowRatioColumn = item.IsChecked; break;
                case "Method": s.ShowMethodColumn = item.IsChecked; break;
            }
        });
    }

    private async void OnShowEnginesClick(object sender, RoutedEventArgs e)
    {
        var lines = new List<string>
        {
            $"• 7-Zip motoru (7z.dll): {(ViewModel.Engine.IsAvailable ? "Etkin" : "Eksik")}",
            $"• 7-Zip ZS ek motoru (7z-zs.dll): {(ViewModel.Engine.HasZstd ? "Etkin (Zstandard, Fast LZMA2, Brotli, LZ4, LZ5, Lizard)" : "Eksik")}",
            $"• ZPAQ motoru (zpaqfranz): {(ViewModel.Zpaq.IsAvailable ? "Etkin (.zpaq oluşturma, açma, test, AES-256)" : "Eksik")}",
            "• Yönetilen yedek motor: Etkin (ZIP, TAR, tar.gz, GZip)",
            "",
            "Desteklenen oluşturma biçimleri: 7z, zip, zpaq, tar.zst, tar.xz, tar.lz4, tar.br, tar.lz5, tar.liz, tar.gz, tar.bz2, tar, wim.",
        };
        await Dialogs.ShowAsync(new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Desteklenen biçimler ve motorlar",
            Content = new TextBlock { Text = string.Join("\n", lines), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            CloseButtonText = "Tamam",
        });
    }

    private async void OnAboutClick(object sender, RoutedEventArgs e)
    {
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
        await Dialogs.ShowAsync(new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = $"AFU Zip {version}",
            Content = new TextBlock
            {
                Text = "Windows için sade ve güçlü arşiv yöneticisi.\n7-Zip, 7-Zip ZS (Zstandard, Brotli, LZ4, LZ5, Lizard, Fast LZMA2) ve ZPAQ (zpaqfranz) motorlarıyla çalışır.\n\nMIT lisansı · Açık kaynak",
                TextWrapping = TextWrapping.Wrap,
            },
            CloseButtonText = "Tamam",
        });
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => Close();

    // --- Ayarlar ----------------------------------------------------------------------------------

    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

    public void OpenSettings()
    {
        if (Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => Equals(t.Tag, SettingsTag)) is not { } item)
        {
            item = new TabViewItem { Tag = SettingsTag, Header = "Ayarlar", IconSource = new FontIconSource { Glyph = "\uE713" } };
            AddView(SettingsTag, new SettingsView(ViewModel.Engine, ViewModel.Zpaq));
            Tabs.TabItems.Add(item);
        }
        Tabs.SelectedItem = item;
    }

    private static KeyboardAccelerator Accelerator(VirtualKeyModifiers modifiers, VirtualKey key, Action action)
    {
        var accelerator = new KeyboardAccelerator { Modifiers = modifiers, Key = key };
        accelerator.Invoked += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        return accelerator;
    }

    // --- Açma ve sürükle-bırak --------------------------------------------------------------------

    private async void OnOpenClick(object sender, RoutedEventArgs e) => await PickAndOpenAsync();

    private async void OnOpenAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await PickAndOpenAsync();
    }

    private async Task PickAndOpenAsync()
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        picker.FileTypeFilter.Add("*");
        foreach (var file in await picker.PickMultipleFilesAsync())
            await ViewModel.OpenAsync(file.Path);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems) && !e.DataView.Contains(ArchiveView.InternalDragFormat))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Aç veya arşivle";
            HighlightDrop(true);
        }
    }

    private void OnDragLeave(object sender, DragEventArgs e) => HighlightDrop(false);

    private void HighlightDrop(bool active) => DropHighlight.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        HighlightDrop(false);
        if (!e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(ArchiveView.InternalDragFormat))
            return;

        var deferral = e.GetDeferral();
        IReadOnlyList<IStorageItem> items;
        try
        {
            items = await e.DataView.GetStorageItemsAsync();
        }
        finally
        {
            deferral.Complete();
        }

        var toPack = new List<string>();
        foreach (var item in items)
        {
            if (item is StorageFile file && DiskItem.IsOpenableArchive(file.Path))
                await ViewModel.OpenAsync(file.Path);
            else if (!string.IsNullOrEmpty(item.Path))
                toPack.Add(item.Path);
        }

        if (toPack.Count > 0)
            await ShowCreateDialogAsync(toPack);
    }

    // --- Oluşturma --------------------------------------------------------------------------------

    private async void OnCreateClick(object sender, RoutedEventArgs e) => await ShowCreateDialogAsync([]);

    private async void OnCreateAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowCreateDialogAsync([]);
    }

    internal async Task ShowCreateDialogWhenReadyAsync(IReadOnlyList<string> sources)
    {
        await WindowTheme.WhenReadyAsync(this);
        await ShowCreateDialogAsync(sources);
    }

    private async Task ShowCreateDialogAsync(IEnumerable<string> sources)
    {
        var viewModel = ViewModel.NewCreateArchive(sources);
        if (await CreateArchivePanel.ShowAsync(Content.XamlRoot, () => Handle, viewModel) is { } request)
            App.ShowJob(ViewModel.CreateArchive(request));
    }

    // --- Windows ile bütünleşme -------------------------------------------------------------------

    private void OnSuggestionRegister(object sender, RoutedEventArgs e)
    {
        try
        {
            var modern = ShellIntegration.Register();
            ShellSuggestion.IsOpen = false;
            ShowToast(ShellIntegration.RegisteredMessage(modern), NoticeKind.Success);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            AppLog.Error("Kabuk kaydı", ex);
            ShowToast($"Kayıt defterine yazılamadı: {ex.Message}", NoticeKind.Error);
        }
    }

    private void OnSuggestionClosed(InfoBar sender, object args) =>
        SettingsStore.Update(x => x.HideShellSuggestion = true, notify: false);
}
