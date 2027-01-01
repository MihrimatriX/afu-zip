using AfuZip.App.Services;
using AfuZip.App.ViewModels;
using AfuZip.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace AfuZip.App.Views;

/// <summary>Bir sekmenin içeriği. Görünüm modeli kurucuda verilir; tüm x:Bind'ler ona bağlanır.</summary>
public sealed partial class ArchiveView : UserControl
{
    /// <summary>Uygulamanın kendi sürüklemesi: listeye veya pencereye geri bırakılınca "ekle/aç" sayılmasın.</summary>
    internal const string InternalDragFormat = "AfuZip.InternalDrag";

    private const double MinTreeWidth = 136;
    private const double MaxTreeWidth = 440;
    private const double MinListWidth = 380; // liste bundan dar kalacaksa ağaç gizlenir

    private readonly Func<nint> _windowHandle;
    private bool _closed;
    private readonly MenuFlyout _entryMenu, _emptyMenu;
    private MenuFlyoutItem _openItem = null!, _renameItem = null!, _deleteItem = null!;

    public ArchiveView(ArchiveTabViewModel viewModel, Func<nint> windowHandle)
    {
        ViewModel = viewModel;
        _windowHandle = windowHandle;
        InitializeComponent();

        _entryMenu = BuildEntryMenu();
        _emptyMenu = BuildEmptyMenu();
        BuildColumns();
        TreeSplitter.Dragged += OnTreeSplitterDragged;
        TreeSplitter.DragCompleted += () => SettingsStore.Update(x => x.TreeWidth = TreeColumn.Width.Value, notify: false);
        viewModel.ItemRevealed += OnItemRevealed;
        // Farenin yan düğmeleri: geri ve ileri (liste satırları olayı "işlendi" saysa da).
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnAnyPointerPressed), handledEventsToo: true);

        SettingsStore.Changed += ApplyLayout;
        // Gizli sekmedeyken başka sekmede değişen ağaç genişliği, sekmeye dönünce uygulanır.
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            if (Visibility == Visibility.Visible)
                ApplyLayout();
        });
        ApplyLayout();
    }

    /// <summary>Sekme kapanırken: ayar olaylarından çık.</summary>
    public void Close()
    {
        if (_closed)
            return;
        _closed = true;
        SettingsStore.Changed -= ApplyLayout;
        ViewModel.ItemRevealed -= OnItemRevealed;
    }

    public ArchiveTabViewModel ViewModel { get; }

    // --- Çıkarma ve test -------------------------------------------------------------------------

    /// <summary>Uzun süren her iş ilerleme penceresinde görünür; hemen bitenler pencere açmaz (<see cref="App.ShowJob"/>).</summary>
    private static void Show(ShellJob? job)
    {
        if (job is not null)
            App.ShowJob(job);
    }

    /// <summary>Seçim varsa yalnızca seçilenler, yoksa arşivin tamamı.</summary>
    private ExtractScope Scope => ViewModel.HasSelection ? ExtractScope.Selection : ExtractScope.All;

    private void OnExtract(object sender, RoutedEventArgs e) => Show(ViewModel.ExtractHere(Scope));

    private void OnExtractAllHere(object sender, RoutedEventArgs e) => Show(ViewModel.ExtractHere(ExtractScope.All));

    private async void OnExtractTo(object sender, RoutedEventArgs e)
    {
        var scope = Scope;
        if (await PickFolderAsync() is { } folder)
            Show(ViewModel.ExtractTo(scope, folder));
    }

    private void OnExtractSelectionHere(object sender, RoutedEventArgs e) => Show(ViewModel.ExtractHere(ExtractScope.Selection));

    private async void OnExtractSelectionTo(object sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync() is { } folder)
            Show(ViewModel.ExtractTo(ExtractScope.Selection, folder));
    }

    private async void OnExtractAllTo(object sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync() is { } folder)
            Show(ViewModel.ExtractTo(ExtractScope.All, folder));
    }

    private void OnTest(object sender, RoutedEventArgs e) => Show(ViewModel.Test());

    private async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle());
        picker.FileTypeFilter.Add("*");
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    // --- Gezinme ---------------------------------------------------------------------------------

    private async void OnBreadcrumbClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is BreadcrumbSegment segment)
            await GoAsync(ViewModel.NavigateToSegmentAsync(segment));
    }

    private async void OnBack(object sender, RoutedEventArgs e) => await GoAsync(ViewModel.GoBackAsync());

    private async void OnForward(object sender, RoutedEventArgs e) => await GoAsync(ViewModel.GoForwardAsync());

    private async void OnUp(object sender, RoutedEventArgs e) => await GoAsync(ViewModel.GoUpAsync());

    /// <summary>Gidilen yerde odak listededir: basılan düğme kapanınca odak arama kutusuna kaçmasın, ok tuşları çalışsın.</summary>
    private async Task GoAsync(Task navigation)
    {
        await navigation;
        FocusList();
    }

    private async void OnAnyPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsXButton1Pressed)
            await GoAsync(ViewModel.GoBackAsync());
        else if (buttons.IsXButton2Pressed)
            await GoAsync(ViewModel.GoForwardAsync());
    }

    /// <summary>Geri ya da yukarı gidilince içinden çıkılan klasör seçilir ve görünür.</summary>
    private void OnItemRevealed(EntryItem item)
    {
        EntriesList.SelectedItem = item;
        EntriesList.ScrollIntoView(item);
    }

    // --- Klasör ağacı ----------------------------------------------------------------------------

    /// <summary>Satırın oku: açıkken aşağı, kapalıyken sağa bakar.</summary>
    public static string Chevron(bool isExpanded) => isExpanded ? "\uE70D" : "\uE76C";

    private void OnFolderSelected(object sender, SelectionChangedEventArgs e)
    {
        if (FolderList.SelectedItem is not FolderRow row)
            return;
        ViewModel.Navigate(row.Path);
        FolderList.ScrollIntoView(row);
    }

    private void OnToggleFolder(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is FolderRow row)
            ViewModel.ToggleFolder(row);
    }

    private void OnFolderDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // Oka art arda basmak da "çift tıklama" sayılır; o düğmenin kendi işidir.
        if (e.OriginalSource is FrameworkElement { DataContext: FolderRow row } source && FindParent<Button>(source) is null)
            ViewModel.ToggleFolder(row);
    }

    /// <summary>Explorer ağacındaki gibi: Sağ açar ya da ilk alt klasöre iner, Sol kapatır ya da üst klasöre çıkar.</summary>
    private void OnFolderKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FolderList.SelectedItem is not FolderRow row)
            return;
        switch (e.Key)
        {
            case VirtualKey.Right:
                e.Handled = true;
                if (!row.IsExpanded)
                    ViewModel.ToggleFolder(row);
                else
                    SelectFolder(FolderList.Items.OfType<FolderRow>().SkipWhile(r => r != row).Skip(1).FirstOrDefault());
                break;
            case VirtualKey.Left:
                e.Handled = true;
                if (row.IsExpanded)
                    ViewModel.ToggleFolder(row);
                else
                    SelectFolder(ViewModel.ParentOf(row));
                break;
        }
    }

    private void SelectFolder(FolderRow? row)
    {
        if (row is null)
            return;
        FolderList.SelectedItem = row;
        FolderList.ScrollIntoView(row);
        (FolderList.ContainerFromItem(row) as Control)?.Focus(FocusState.Keyboard);
    }

    private static T? FindParent<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null and not T)
            element = VisualTreeHelper.GetParent(element);
        return element as T;
    }

    // --- Liste -----------------------------------------------------------------------------------

    private void OnSortClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<SortColumn>(tag, out var column))
            ViewModel.SortBy(column);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Select(EntriesList.SelectedItems.OfType<EntryItem>().ToList());

    private async void OnItemDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // Boş yere ya da kaydırma çubuğuna çift tıklamak seçili öğeyi açmasın.
        if ((e.OriginalSource as FrameworkElement)?.DataContext is EntryItem item)
            await OpenAsync(item);
    }

    private async Task OpenAsync(EntryItem item)
    {
        await ViewModel.ActivateAsync(item);
        // Liste değişince odak kaybolur; ok tuşlarıyla gezmeye devam edilebilsin.
        if (item.IsFolder || item.IsArchive)
            FocusList();
    }

    private void FocusList()
    {
        EntriesList.UpdateLayout(); // yeni listenin satırları ölçülmeden odaklanamaz
        if (EntriesList.SelectedItem is { } selected && EntriesList.ContainerFromItem(selected) is Control container)
            container.Focus(FocusState.Programmatic);
        else
            EntriesList.Focus(FocusState.Programmatic);
    }

    /// <summary>Boş yere tıklamak seçimi kaldırır.</summary>
    private void OnListTapped(object sender, TappedRoutedEventArgs e)
    {
        if (FindParent<ListViewItem>(e.OriginalSource as DependencyObject) is null)
            EntriesList.SelectedItem = null;
    }

    private string _typed = "";
    private long _typedAt;

    /// <summary>Harf yazınca o harflerle başlayan öğeye gider; aynı harfe basmayı sürdürmek sıradakine geçer.</summary>
    private void OnListCharacter(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        var now = Environment.TickCount64;
        if (now - _typedAt > 1000)
            _typed = "";
        if (char.IsControl(e.Character) || (e.Character == ' ' && _typed.Length == 0) || ViewModel.Items.Count == 0)
            return;
        _typedAt = now;
        _typed += e.Character;
        e.Handled = true;

        var items = ViewModel.Items;
        var cycling = _typed.Distinct().Count() == 1;
        var prefix = cycling ? _typed[..1] : _typed;
        var start = EntriesList.SelectedIndex;
        if (cycling || start < 0)
            start++;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[(start + i) % items.Count];
            if (!item.Item.Name.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
                continue;
            EntriesList.SelectedItem = item;
            EntriesList.ScrollIntoView(item);
            FocusList();
            return;
        }
    }

    private async void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter when EntriesList.SelectedItem is EntryItem item:
                e.Handled = true;
                await OpenAsync(item);
                break;
            case VirtualKey.Back:
                e.Handled = true;
                await GoAsync(ViewModel.GoUpAsync());
                break;
            // Del ve F2 yalnızca liste odaktayken: arama kutusunda Del metni silmeli, dosyayı değil.
            case VirtualKey.Delete when ViewModel.CanDelete:
                e.Handled = true;
                await ConfirmDeleteAsync();
                break;
            case VirtualKey.F2 when ViewModel.CanRename && EntriesList.SelectedItem is EntryItem renamed:
                e.Handled = true;
                await PromptRenameAsync(renamed);
                break;
        }
    }

    // --- Sağ tık menüsü ----------------------------------------------------------------------------

    private MenuFlyout BuildEntryMenu()
    {
        var menu = new MenuFlyout();
        _openItem = Item("Aç", "Enter", async (_, _) =>
        {
            if (EntriesList.SelectedItem is EntryItem item)
                await OpenAsync(item);
        });
        menu.Items.Add(_openItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Buraya çıkar", null, OnExtractSelectionHere));
        menu.Items.Add(Item("Başka klasöre çıkar…", null, OnExtractSelectionTo));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(_renameItem = Item("Yeniden adlandır", "F2", OnRename));
        menu.Items.Add(_deleteItem = Item("Sil", "Del", OnDelete));
        return menu;
    }

    /// <summary>Listede boş yere sağ tıklayınca: arşivin bütünüyle ilgili işler.</summary>
    private MenuFlyout BuildEmptyMenu()
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item("Tümünü buraya çıkar", "Ctrl+E", OnExtractAllHere));
        menu.Items.Add(Item("Tümünü başka klasöre çıkar…", null, OnExtractAllTo));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Dosya ekle…", null, OnAddFiles));
        menu.Items.Add(Item("Klasör ekle…", null, OnAddFolder));
        menu.Opening += (_, _) =>
        {
            foreach (var item in menu.Items.Skip(3))
                item.IsEnabled = ViewModel.CanEdit;
        };
        return menu;
    }

    private static MenuFlyoutItem Item(string text, string? shortcut, RoutedEventHandler click)
    {
        var item = new MenuFlyoutItem { Text = text };
        if (shortcut is not null)
            item.KeyboardAcceleratorTextOverride = shortcut;
        item.Click += click;
        return item;
    }

    /// <summary>Sağ tıklanan öğe seçili değilse önce o seçilir (Gezgin gibi), sonra menü açılır.</summary>
    private void OnListContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!ViewModel.HasArchive)
            return;
        args.Handled = true;
        var hasPoint = args.TryGetPosition(EntriesList, out var point);
        if (FindParent<ListViewItem>(args.OriginalSource as DependencyObject) is { } container)
        {
            if (EntriesList.ItemFromContainer(container) is EntryItem item && !EntriesList.SelectedItems.Contains(item))
                EntriesList.SelectedItem = item;
        }
        else if (hasPoint)
        {
            EntriesList.SelectedItem = null;
        }
        if (EntriesList.SelectedItems.Count == 0)
        {
            _emptyMenu.ShowAt(EntriesList, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = point });
            return;
        }

        _openItem.IsEnabled = EntriesList.SelectedItems.Count == 1;
        _renameItem.IsEnabled = ViewModel.CanEdit && EntriesList.SelectedItems.Count == 1;
        _deleteItem.IsEnabled = ViewModel.CanEdit;
        if (hasPoint)
            _entryMenu.ShowAt(EntriesList, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = point });
        else if (EntriesList.ContainerFromItem(EntriesList.SelectedItem) is FrameworkElement row)
            // Klavyeden (Shift+F10, menü tuşu): satırın sol altında, Explorer gibi.
            _entryMenu.ShowAt(row, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
            {
                Position = new Windows.Foundation.Point(40, row.ActualHeight),
            });
    }

    // --- Düzenleme -------------------------------------------------------------------------------

    private async void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle());
        picker.FileTypeFilter.Add("*");
        var files = await picker.PickMultipleFilesAsync();
        if (files.Count > 0)
            await AddWithConfirmationAsync([.. files.Select(f => f.Path)]);
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync() is { } folder)
            await AddWithConfirmationAsync([folder]);
    }

    /// <summary>Arşivde aynı adlı dosya varsa sessizce değiştirmek yerine sorar: değiştir, atla veya vazgeç.</summary>
    private async Task AddWithConfirmationAsync(IReadOnlyList<string> paths)
    {
        if (!ViewModel.CanEdit)
            return;

        IReadOnlyList<string> conflicts;
        try
        {
            conflicts = await ViewModel.FindAddConflictsAsync(paths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.ShowAsync(new ContentDialog { XamlRoot = XamlRoot, Title = "Eklenemedi", Content = ex.Message, CloseButtonText = "Tamam" });
            return;
        }

        var policy = ConflictPolicy.Replace;
        if (conflicts.Count > 0)
        {
            var list = string.Join("\n", conflicts.Take(8)) + (conflicts.Count > 8 ? $"\n… ve {conflicts.Count - 8:N0} dosya daha" : "");
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = conflicts.Count == 1 ? "Bu dosya arşivde zaten var" : $"{conflicts.Count:N0} dosya arşivde zaten var",
                Content = new ScrollViewer
                {
                    MaxHeight = 240,
                    Content = new TextBlock { Text = list, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                },
                PrimaryButtonText = "Değiştir",
                SecondaryButtonText = "Atla",
                CloseButtonText = "Vazgeç",
                DefaultButton = ContentDialogButton.Secondary,
            };
            policy = await Dialogs.ShowAsync(dialog) switch
            {
                ContentDialogResult.Primary => ConflictPolicy.Replace,
                ContentDialogResult.Secondary => ConflictPolicy.Skip,
                _ => (ConflictPolicy)(-1),
            };
            if (!Enum.IsDefined(policy))
                return;
        }

        Show(ViewModel.Add(paths, policy));
    }

    private async void OnDelete(object sender, RoutedEventArgs e) => await ConfirmDeleteAsync();

    private async void OnRename(object sender, RoutedEventArgs e)
    {
        if (EntriesList.SelectedItem is EntryItem item)
            await PromptRenameAsync(item);
    }

    private async Task ConfirmDeleteAsync()
    {
        var selected = EntriesList.SelectedItems.OfType<EntryItem>().ToList();
        if (selected.Count == 0)
            return;

        var what = selected.Count == 1 ? $"\"{selected[0].Item.Name}\"" : $"{selected.Count:N0} öğe";
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Arşivden silinsin mi?",
            Content = $"{what} arşivden silinecek. Bu geri alınamaz.",
            PrimaryButtonText = "Sil",
            CloseButtonText = "Vazgeç",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await Dialogs.ShowAsync(dialog) == ContentDialogResult.Primary)
            Show(ViewModel.DeleteSelection());
    }

    private async Task PromptRenameAsync(EntryItem item)
    {
        var name = item.Item.Name;
        var box = new TextBox { Text = name, AcceptsReturn = false };
        // Explorer gibi: uzantı hariç adı seç.
        box.Loaded += (_, _) =>
        {
            var dot = item.IsFolder ? -1 : name.LastIndexOf('.');
            box.Select(0, dot > 0 ? dot : name.Length);
            box.Focus(FocusState.Programmatic);
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Yeniden adlandır",
            Content = box,
            PrimaryButtonText = "Yeniden adlandır",
            CloseButtonText = "Vazgeç",
            DefaultButton = ContentDialogButton.Primary,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0 && box.Text.Trim() != name;
        dialog.IsPrimaryButtonEnabled = false;

        if (await Dialogs.ShowAsync(dialog) == ContentDialogResult.Primary)
            Show(ViewModel.Rename(item, box.Text.Trim()));
    }

    // --- Dışarı sürükleme ve dışarıda düzenleme ---------------------------------------------------

    /// <summary>
    /// Dosyalar sürükleme başlarken değil, Explorer'a bırakıldığı anda çıkarılır (gecikmeli veri): vazgeçilen
    /// sürüklemede hiçbir şey çıkarılmaz, büyük dosyalarda sürükleme takılmaz.
    /// </summary>
    private void OnDragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        var items = e.Items.OfType<EntryItem>().ToList();
        if (items.Count == 0 || !ViewModel.HasArchive)
        {
            e.Cancel = true;
            return;
        }

        e.Data.RequestedOperation = DataPackageOperation.Copy;
        e.Data.SetData(InternalDragFormat, ViewModel.ArchivePath);
        e.Data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var storage = new List<IStorageItem>();
                foreach (var path in await ViewModel.ExtractForDragAsync(items))
                {
                    storage.Add(Directory.Exists(path)
                        ? await StorageFolder.GetFolderFromPathAsync(path)
                        : await StorageFile.GetFileFromPathAsync(path));
                }
                request.SetData(storage);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArchivePasswordException)
            {
                // Bırakma hedefi veri alamaz; Explorer işlemi sessizce iptal eder.
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    private void OnApplyExternalEdits(object sender, RoutedEventArgs e)
    {
        foreach (var job in ViewModel.ApplyExternalEdits())
            Show(job);
    }

    private void OnDismissExternalEdits(InfoBar sender, object args) => ViewModel.DismissExternalEdits();

    private void OnListDragOver(object sender, DragEventArgs e)
    {
        if (!ViewModel.CanEdit || !e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(InternalDragFormat))
            return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Arşive ekle";
        e.Handled = true;
    }

    private async void OnListDrop(object sender, DragEventArgs e)
    {
        if (!ViewModel.CanEdit || !e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(InternalDragFormat))
            return;
        // Pencerenin "arşivi aç" bırakma davranışına geçmesin.
        e.Handled = true;
        var deferral = e.GetDeferral();
        List<string> paths;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            paths = [.. items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p))];
        }
        finally
        {
            deferral.Complete();
        }
        if (paths.Count > 0)
            await AddWithConfirmationAsync(paths);
    }

    // --- Yerleşim: yoğunluk, klasör ağacı ve sütunlar ---------------------------------------------

    private void ApplyLayout()
    {
        if (_closed)
            return;
        ApplyDensity();
        LayOutTree();
        UpdateColumns(ListPane.ActualWidth);
    }

    /// <summary>Kompakt ve normal görünüm yoğunluğu: araç çubukları, liste satırları ve başlık hizası birlikte değişir.</summary>
    private void ApplyDensity()
    {
        var settings = SettingsStore.Current;
        var compact = settings.Density == UiDensity.Compact;
        var resources = Application.Current.Resources;

        NavBarRow.Height = new GridLength(compact ? 36 : 42);
        CommandBarRow.Height = new GridLength(compact ? 36 : 42);
        HeaderRow.Height = new GridLength(compact ? 26 : 28);
        StatusBarRow.Height = new GridLength(compact ? 24 : 28);

        AddressBar.Height = compact ? 28 : 32;
        AddressBreadcrumb.FontSize = compact ? 13 : 14;
        SearchBox.TextBoxStyle = (Style)resources[compact ? "CompactSearchTextBoxStyle" : "NormalSearchTextBoxStyle"];

        var iconStyle = (Style)resources[compact ? "CompactIconButtonStyle" : "IconButtonStyle"];
        BackButton.Style = iconStyle;
        ForwardButton.Style = iconStyle;
        UpButton.Style = iconStyle;
        ColumnsButton.Style = iconStyle;

        var actionHeight = compact ? 28 : 32;
        ExtractButton.Height = actionHeight;
        ExtractMenuButton.Height = actionHeight;
        ExtractButton.Padding = compact ? new Thickness(10, 0, 10, 0) : new Thickness(12, 0, 12, 0);
        ExtractButtonText.FontSize = compact ? 13 : 14;

        var toolbarStyle = (Style)resources[compact ? "CompactToolbarButtonStyle" : "NormalToolbarButtonStyle"];
        AddButton.Style = toolbarStyle;
        DeleteButton.Style = toolbarStyle;
        TestButton.Style = toolbarStyle;
        InfoButton.Style = toolbarStyle;

        TreeToggleButton.IsChecked = settings.ShowFolderTree;
        TreeToggleButton.Height = compact ? 26 : 28;
        TreeToggleButton.Width = compact ? 28 : 32;

        DensityToggleButton.IsChecked = compact;
        DensityToggleButton.Height = compact ? 26 : 28;
        DensityLabel.Text = compact ? "Kompakt" : "Normal";
        ToolTipService.SetToolTip(DensityToggleButton, compact
            ? "Kompakt görünüm açık — Normal görünüme geçmek için tıklayın"
            : "Normal görünüm — Kompakt görünüme geçmek için tıklayın");

        HeaderGrid.Padding = compact ? new Thickness(10, 0, 10, 0) : new Thickness(14, 0, 12, 0);
        EntriesList.ItemContainerStyle = (Style)resources[compact ? "CompactRowStyle" : "NormalRowStyle"];
        FolderList.ItemContainerStyle = (Style)resources[compact ? "CompactFolderRowStyle" : "NormalFolderRowStyle"];
    }

    private void OnTreeToggleClick(object sender, RoutedEventArgs e) =>
        SettingsStore.Update(x => x.ShowFolderTree = TreeToggleButton.IsChecked == true);

    private void OnDensityToggleClick(object sender, RoutedEventArgs e) =>
        SettingsStore.Update(x => x.Density = DensityToggleButton.IsChecked == true ? UiDensity.Compact : UiDensity.Normal);

    private void OnColumnsClick(object sender, RoutedEventArgs e) =>
        ColumnMenu.ShowAt(ColumnsButton, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight,
        });

    /// <summary>Dar pencerede ağaç ve ikincil düğme etiketleri gizlenir; liste ve komutlar okunur kalır.</summary>
    private void LayOutTree()
    {
        var settings = SettingsStore.Current;
        var compact = settings.Density == UiDensity.Compact;
        var width = Math.Clamp(settings.TreeWidth, MinTreeWidth, MaxTreeWidth);
        var total = Root.ActualWidth;
        var visible = settings.ShowFolderTree && (total <= 0 || total - width >= MinListWidth);
        TreeColumn.Width = new GridLength(visible ? width : 0);
        FolderList.Visibility = TreeSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SearchColumn.Width = new GridLength(total is > 0 and < 720 ? 148 : compact ? 210 : 230);

        DensityLabel.Visibility = total <= 0 || total >= 780 ? Visibility.Visible : Visibility.Collapsed;
        var showSecondaryLabels = total <= 0 || total >= 660;
        TestLabel.Visibility = showSecondaryLabels ? Visibility.Visible : Visibility.Collapsed;
        InfoLabel.Visibility = showSecondaryLabels ? Visibility.Visible : Visibility.Collapsed;
        DeleteLabel.Visibility = total <= 0 || total >= 580 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnBodySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width)
            LayOutTree();
    }

    private void OnTreeSplitterDragged(double delta) => TreeColumn.Width = new GridLength(
        Math.Clamp(TreeColumn.Width.Value + delta, MinTreeWidth, Math.Clamp(Root.ActualWidth - MinListWidth, MinTreeWidth, MaxTreeWidth)));

    /// <param name="Rank">Yer daraldıkça büyük olan önce gizlenir.</param>
    private sealed record ListColumn(string Name, string Label, double Width, double MinWidth, int Rank,
        Func<AppSettings, bool> IsOn, Action<AppSettings, bool>? Set = null);

    // Explorer'daki sıra. Ad her zaman vardır ve kalan yeri kaplar; Grid sütunu = sıra + 1.
    private static readonly ListColumn[] Columns =
    [
        new("Modified", "Değiştirme tarihi", 128, 80, 1, s => s.ShowModifiedColumn, (s, on) => s.ShowModifiedColumn = on),
        new("Type", "Tür", 132, 60, 2, s => s.ShowTypeColumn, (s, on) => s.ShowTypeColumn = on),
        new("Size", "Boyut", 84, 60, 0, _ => true),
        new("PackedSize", "Sıkıştırılmış boyut", 96, 60, 5, s => s.ShowPackedColumn, (s, on) => s.ShowPackedColumn = on),
        new("Ratio", "Oran", 58, 50, 3, s => s.ShowRatioColumn, (s, on) => s.ShowRatioColumn = on),
        new("Method", "Yöntem", 116, 64, 4, s => s.ShowMethodColumn, (s, on) => s.ShowMethodColumn = on),
    ];

    private const double MinNameWidth = 180;
    private double[] _columnWidths = new double[Columns.Length]; // 0: gizli

    private void BuildColumns()
    {
        foreach (var column in Columns.Where(c => c.Set is not null))
        {
            var item = new ToggleMenuFlyoutItem { Text = column.Label, Tag = column };
            item.Click += (_, _) => SettingsStore.Update(x => column.Set!(x, item.IsChecked));
            ColumnMenu.Items.Add(item);
        }
        foreach (var handle in HeaderGrid.Children.OfType<SplitterHandle>())
        {
            var index = Grid.GetColumn(handle) - 1;
            handle.Dragged += delta => ResizeColumn(index, delta);
            handle.DragCompleted += SaveColumnWidths;
        }
    }

    private void OnColumnMenuOpening(object? sender, object e)
    {
        foreach (var item in ColumnMenu.Items.OfType<ToggleMenuFlyoutItem>())
            item.IsChecked = ((ListColumn)item.Tag).IsOn(SettingsStore.Current);
    }

    private void OnListPaneSizeChanged(object sender, SizeChangedEventArgs e) => UpdateColumns(e.NewSize.Width);

    /// <summary>Açık sütunlar, ad sütununa yer kalacak kadar (öncelik sırasıyla) gösterilir.</summary>
    private void UpdateColumns(double listWidth)
    {
        if (listWidth <= 0)
            return;
        var settings = SettingsStore.Current;
        var available = listWidth - HeaderGrid.Padding.Left - HeaderGrid.Padding.Right - MinNameWidth;
        var widths = new double[Columns.Length];
        foreach (var (column, index) in Columns.Select((c, i) => (c, i)).Where(x => x.c.IsOn(settings)).OrderBy(x => x.c.Rank))
        {
            var width = Math.Max(column.MinWidth, settings.ColumnWidths.GetValueOrDefault(column.Name, column.Width));
            if (available < width)
                break;
            widths[index] = width;
            available -= width;
        }
        SetColumns(widths);
    }

    /// <summary>Çizgi imleci izler: solundaki sütun genişler, sağındaki daralır (ya da tersi).</summary>
    private void ResizeColumn(int right, double delta)
    {
        var left = right - 1; // -1: ad
        while (left >= 0 && _columnWidths[left] == 0)
            left--;
        var leftSpare = left < 0 ? HeaderGrid.ColumnDefinitions[0].ActualWidth - MinNameWidth : _columnWidths[left] - Columns[left].MinWidth;
        var rightSpare = _columnWidths[right] - Columns[right].MinWidth;
        delta = Math.Clamp(delta, -Math.Max(0, leftSpare), Math.Max(0, rightSpare));
        if (delta == 0)
            return;
        double[] widths = [.. _columnWidths];
        widths[right] -= delta;
        if (left >= 0)
            widths[left] += delta;
        SetColumns(widths);
    }

    private void SaveColumnWidths() => SettingsStore.Update(x =>
    {
        for (var i = 0; i < Columns.Length; i++)
        {
            if (_columnWidths[i] > 0)
                x.ColumnWidths[Columns[i].Name] = Math.Round(_columnWidths[i]);
        }
    }, notify: false);

    private void SetColumns(double[] widths)
    {
        if (HeaderGrid.ColumnDefinitions.Count > 0 && widths.SequenceEqual(_columnWidths))
            return;
        _columnWidths = widths;
        ApplyColumns(HeaderGrid);
        foreach (var child in HeaderGrid.Children.OfType<FrameworkElement>().Where(c => Grid.GetColumn(c) > 0))
            child.Visibility = widths[Grid.GetColumn(child) - 1] > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (EntriesList.ItemsPanelRoot is { } panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is ListViewItem { ContentTemplateRoot: Grid row })
                    ApplyColumns(row);
            }
        }
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer?.ContentTemplateRoot is Grid row)
            ApplyColumns(row);
    }

    private void ApplyColumns(Grid grid)
    {
        if (grid.ColumnDefinitions.Count == 0)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var width in _columnWidths)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            return;
        }
        for (var i = 0; i < _columnWidths.Length; i++)
        {
            if (grid.ColumnDefinitions[i + 1].Width.Value != _columnWidths[i])
                grid.ColumnDefinitions[i + 1].Width = new GridLength(_columnWidths[i]);
        }
    }

    /// <summary>Arşiv bilgisi, düğmesinin altında düzenli bir tabloda.</summary>
    private void OnShowInfo(object sender, RoutedEventArgs e)
    {
        var resources = Application.Current.Resources;
        var panel = new StackPanel { Spacing = 8, MinWidth = 240, MaxWidth = 360 };
        panel.Children.Add(new TextBlock
        {
            Text = ViewModel.Title,
            Style = (Style)resources["BodyStrongTextBlockStyle"],
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var table = new Grid { ColumnSpacing = 16, RowSpacing = 4 };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var labelStyle = (Style)resources["NoteLineStyle"];
        for (var i = 0; i < ViewModel.ArchiveInfoRows.Count; i++)
        {
            var (label, value) = ViewModel.ArchiveInfoRows[i];
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var left = new TextBlock { Text = label, Style = labelStyle };
            var right = new TextBlock
            {
                Text = value,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(left, i);
            Grid.SetRow(right, i);
            Grid.SetColumn(right, 1);
            table.Children.Add(left);
            table.Children.Add(right);
        }
        panel.Children.Add(table);

        if (ViewModel.ArchiveWarnings.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.Join("\n", ViewModel.ArchiveWarnings.Select(w => $"⚠ {w}")),
                Style = (Style)resources["CautionTextStyle"],
                IsTextSelectionEnabled = true,
            });
        }

        new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft }
            .ShowAt(InfoButton);
    }

    // --- Klavye kısayolları ----------------------------------------------------------------------

    private void OnFocusSearch(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Programmatic);
    }

    /// <summary>Esc aramadan çıkar ve listeye döner.</summary>
    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape)
            return;
        e.Handled = true;
        SearchBox.Text = "";
        ViewModel.SearchText = "";
        EntriesList.Focus(FocusState.Keyboard);
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.SuggestionChosen)
            ViewModel.SearchText = sender.Text;
    }

    private void OnExtractHereAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Show(ViewModel.ExtractHere(Scope));
    }

    private async void OnUpAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await GoAsync(ViewModel.GoUpAsync());
    }

    private async void OnBackAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await GoAsync(ViewModel.GoBackAsync());
    }

    private async void OnForwardAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await GoAsync(ViewModel.GoForwardAsync());
    }
}
