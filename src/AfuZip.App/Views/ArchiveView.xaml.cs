using AfuZip.App.Services;
using AfuZip.App.ViewModels;
using AfuZip.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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

    private const double MinTreeWidth = 140;
    private const double MaxTreeWidth = 480;

    private readonly Func<nint> _windowHandle;
    private bool _closed;
    private readonly MenuFlyout _entryMenu;
    private MenuFlyoutItem _openItem = null!, _renameItem = null!, _deleteItem = null!;

    public ArchiveView(ArchiveTabViewModel viewModel, Func<nint> windowHandle)
    {
        ViewModel = viewModel;
        _windowHandle = windowHandle;
        InitializeComponent();

        _entryMenu = BuildEntryMenu();
        TreeSplitter.Dragged += OnTreeSplitterDragged;
        TreeSplitter.DragCompleted += () => SettingsStore.Update(x => x.TreeWidth = TreeColumn.Width.Value, notify: false);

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
    }

    public ArchiveTabViewModel ViewModel { get; }

    // --- Çıkarma ve test -------------------------------------------------------------------------

    /// <summary>Uzun işler (çıkarma, test, ekleme) ilerleme penceresinde görünür; silme/yeniden adlandırma anlıktır, açmaz.</summary>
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
            await ViewModel.NavigateToSegmentAsync(segment);
    }

    private void OnFolderInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is FolderNodeViewModel node)
            ViewModel.Navigate(node.Path);
    }

    private void OnSortClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<SortColumn>(tag, out var column))
            ViewModel.SortBy(column);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Select(EntriesList.SelectedItems.OfType<EntryItem>().ToList());

    private async void OnItemDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (EntriesList.SelectedItem is EntryItem item)
            await ViewModel.ActivateAsync(item);
    }

    private async void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter when EntriesList.SelectedItem is EntryItem item:
                e.Handled = true;
                await ViewModel.ActivateAsync(item);
                break;
            case VirtualKey.Back:
                e.Handled = true;
                await ViewModel.GoUpAsync();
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
                await ViewModel.ActivateAsync(item);
        });
        menu.Items.Add(_openItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Buraya çıkar", null, OnExtractSelectionHere));
        menu.Items.Add(Item("Başka klasöre çıkar…", null, OnExtractSelectionTo));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(_renameItem = Item("Yeniden adlandır", "F2", OnRename));
        menu.Items.Add(_deleteItem = Item("Sil", "Del", OnDelete));
        return menu;

        static MenuFlyoutItem Item(string text, string? shortcut, RoutedEventHandler click)
        {
            var item = new MenuFlyoutItem { Text = text };
            if (shortcut is not null)
                item.KeyboardAcceleratorTextOverride = shortcut;
            item.Click += click;
            return item;
        }
    }

    /// <summary>Sağ tıklanan öğe seçili değilse önce o seçilir (Gezgin gibi), sonra menü açılır.</summary>
    private void OnListContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is EntryItem item && !EntriesList.SelectedItems.Contains(item))
            EntriesList.SelectedItem = item;
        if (EntriesList.SelectedItems.Count == 0)
            return;

        args.Handled = true;
        _openItem.IsEnabled = EntriesList.SelectedItems.Count == 1;
        _renameItem.IsEnabled = ViewModel.CanEdit && EntriesList.SelectedItems.Count == 1;
        _deleteItem.IsEnabled = ViewModel.CanEdit;
        if (args.TryGetPosition(EntriesList, out var point))
            _entryMenu.ShowAt(EntriesList, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = point });
        else if (EntriesList.ContainerFromItem(EntriesList.SelectedItem) is FrameworkElement container)
            // Klavyeden (Shift+F10, menü tuşu): satırın sol altında, Gezgin gibi.
            _entryMenu.ShowAt(container, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
            {
                Position = new Windows.Foundation.Point(40, container.ActualHeight),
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

        Show(new ShellJob { Task = ViewModel.Add(paths, policy), Subject = ViewModel.Title, Verb = "güncellendi", Notify = false });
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
            ViewModel.DeleteSelection();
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
            ViewModel.Rename(item, box.Text.Trim());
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

    private void OnApplyExternalEdits(object sender, RoutedEventArgs e) => ViewModel.ApplyExternalEdits();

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

    // --- Yerleşim: klasör ağacı, satır yüksekliği, sütunlar --------------------------------------

    private void ApplyLayout()
    {
        if (_closed)
            return;
        var settings = SettingsStore.Current;

        var tree = settings.ShowFolderTree;
        TreeColumn.Width = new GridLength(tree ? Math.Clamp(settings.TreeWidth, MinTreeWidth, MaxTreeWidth) : 0);
        FolderTree.Visibility = TreeSplitter.Visibility = tree ? Visibility.Visible : Visibility.Collapsed;

        var rowStyle = (Style)Application.Current.Resources[settings.CompactRows ? "CompactRowStyle" : "ComfortRowStyle"];
        if (!ReferenceEquals(EntriesList.ItemContainerStyle, rowStyle))
            EntriesList.ItemContainerStyle = rowStyle;

        UpdateColumns(ListPane.ActualWidth);
    }

    // --- Sütunlar: dar listede öncelik sırasıyla gizlenir ------------------------------------------

    // Boyut, sıkıştırılmış, oran, yöntem, değiştirilme (kenar boşluğu dahil genişlikler).
    private static readonly double[] FullColumnWidths = [96, 96, 64, 132, 140];
    // Yer daraldıkça kalanlar: önce boyut, sonra tarih, oran, yöntem; sıkıştırılmış boyut ilk gizlenen.
    private static readonly int[] ColumnPriority = [0, 4, 2, 3, 1];
    private const double MinNameWidth = 200;
    private double[] _columnWidths = [96, 0, 0, 0, 140]; // XAML'deki başlangıç (ad, boyut, tarih)

    private void OnListPaneSizeChanged(object sender, SizeChangedEventArgs e) => UpdateColumns(e.NewSize.Width);

    /// <summary>Ayarlarda açık olan sütunlar, ad sütununa 200 px kalacak kadar (öncelik sırasıyla) gösterilir.</summary>
    private void UpdateColumns(double listWidth)
    {
        if (listWidth <= 0)
            return;
        var settings = SettingsStore.Current;
        bool[] enabled = [true, settings.ShowPackedColumn, settings.ShowRatioColumn, settings.ShowMethodColumn, settings.ShowModifiedColumn];
        var available = listWidth - HeaderGrid.Padding.Left - HeaderGrid.Padding.Right - MinNameWidth;
        var widths = new double[FullColumnWidths.Length];
        foreach (var column in ColumnPriority)
        {
            if (!enabled[column])
                continue;
            if (available < FullColumnWidths[column])
                break;
            widths[column] = FullColumnWidths[column];
            available -= FullColumnWidths[column];
        }
        if (widths.SequenceEqual(_columnWidths))
            return;

        _columnWidths = widths;
        ApplyColumns(HeaderGrid);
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
        if (grid.ColumnDefinitions.Count != _columnWidths.Length + 1)
            return;
        for (var i = 0; i < _columnWidths.Length; i++)
        {
            if (grid.ColumnDefinitions[i + 1].Width.Value != _columnWidths[i])
                grid.ColumnDefinitions[i + 1].Width = new GridLength(_columnWidths[i]);
        }
    }

    private void OnTreeSplitterDragged(double delta) =>
        TreeColumn.Width = new GridLength(Math.Clamp(TreeColumn.Width.Value + delta, MinTreeWidth, MaxTreeWidth));

    private void OnViewMenuOpening(object? sender, object e)
    {
        var settings = SettingsStore.Current;
        TreeMenuItem.IsChecked = settings.ShowFolderTree;
        CompactMenuItem.IsChecked = settings.CompactRows;
        ModifiedColumnItem.IsChecked = settings.ShowModifiedColumn;
        RatioColumnItem.IsChecked = settings.ShowRatioColumn;
        MethodColumnItem.IsChecked = settings.ShowMethodColumn;
        PackedColumnItem.IsChecked = settings.ShowPackedColumn;
    }

    private void OnToggleColumn(object sender, RoutedEventArgs e) => SettingsStore.Update(x =>
    {
        x.ShowModifiedColumn = ModifiedColumnItem.IsChecked;
        x.ShowRatioColumn = RatioColumnItem.IsChecked;
        x.ShowMethodColumn = MethodColumnItem.IsChecked;
        x.ShowPackedColumn = PackedColumnItem.IsChecked;
    });

    /// <summary>Arşiv bilgisi ⋯ menüsünün altında küçük bir pencerede.</summary>
    private void OnShowInfo(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 8, MaxWidth = 380 };
        panel.Children.Add(new TextBlock
        {
            Text = ViewModel.Title,
            Style = (Style)Application.Current.Resources["LabelTextStyle"],
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        panel.Children.Add(new TextBlock
        {
            Text = ViewModel.ArchiveInfo,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        });
        new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight }
            .ShowAt(MoreButton);
    }

    private void OnToggleTree(object sender, RoutedEventArgs e) => SettingsStore.Update(x => x.ShowFolderTree = TreeMenuItem.IsChecked);

    private void OnToggleCompact(object sender, RoutedEventArgs e) => SettingsStore.Update(x => x.CompactRows = CompactMenuItem.IsChecked);

    // --- Klavye kısayolları ----------------------------------------------------------------------

    private void OnFocusSearch(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ExpandSearch();
    }

    private void OnSearchButtonClick(object sender, RoutedEventArgs e) => ExpandSearch();

    private void ExpandSearch()
    {
        SearchBox.Visibility = Visibility.Visible;
        SearchButton.Visibility = Visibility.Collapsed;
        SearchBox.Focus(FocusState.Programmatic);
    }

    /// <summary>Boş arama kutusu odaktan çıkınca yeniden simgeye döner.</summary>
    private void OnSearchLostFocus(object sender, RoutedEventArgs e)
    {
        if (SearchBox.Text.Length == 0)
            CollapseSearch();
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape)
            return;
        e.Handled = true;
        SearchBox.Text = "";
        ViewModel.SearchText = "";
        CollapseSearch();
        EntriesList.Focus(FocusState.Keyboard);
    }

    private void CollapseSearch()
    {
        SearchBox.Visibility = Visibility.Collapsed;
        SearchButton.Visibility = Visibility.Visible;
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
        await ViewModel.GoUpAsync();
    }
}
