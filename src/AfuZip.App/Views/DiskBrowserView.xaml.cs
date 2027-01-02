using System.Diagnostics;
using AfuZip.App.Services;
using AfuZip.App.ViewModels;
using AfuZip.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace AfuZip.App.Views;

/// <summary>WinRAR / 7-Zip tarzı yerel klasör ve sürücü gezgini.</summary>
public sealed partial class DiskBrowserView : UserControl
{
    private const double MinTreeWidth = 136;
    private const double MaxTreeWidth = 360;
    private const double MinListWidth = 360;
    private const double MinNameWidth = 180;

    private readonly MenuFlyout _itemMenu;
    private MenuFlyoutItem _openItem = null!, _compressItem = null!, _extractHereItem = null!, _extractToItem = null!,
        _testItem = null!, _deleteItem = null!;
    private MenuFlyoutSeparator _archiveSep = null!;
    private double[] _columnWidths = [132, 148, 92]; // Modified, Type, Size

    public DiskBrowserView(DiskBrowserViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        _itemMenu = BuildContextMenu();
        WireColumnSplitters();
        TreeSplitter.Dragged += OnTreeSplitterDragged;
        TreeSplitter.DragCompleted += () => SettingsStore.Update(x => x.TreeWidth = TreeColumn.Width.Value, notify: false);
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnAnyPointerPressed), handledEventsToo: true);

        SettingsStore.Changed += ApplyLayout;
        Unloaded += (_, _) => SettingsStore.Changed -= ApplyLayout;
        ApplyLayout();
    }

    public DiskBrowserViewModel ViewModel { get; }

    public event Action<string>? ArchiveOpenRequested;
    public event Action<IReadOnlyList<string>>? CompressRequested;
    public event Action<string>? ExtractHereRequested;
    public event Action<string>? ExtractToRequested;
    public event Action<string>? TestRequested;

    public void FocusList()
    {
        EntriesList.UpdateLayout();
        EntriesList.Focus(FocusState.Programmatic);
    }

    public void FocusFilter() => FilterBox.Focus(FocusState.Programmatic);

    public void SelectAll()
    {
        EntriesList.SelectedItems.Clear();
        foreach (var item in ViewModel.Items)
        {
            if (!item.IsParent)
                EntriesList.SelectedItems.Add(item);
        }
    }

    public void InvertSelection()
    {
        var current = EntriesList.SelectedItems.OfType<DiskItem>().ToHashSet();
        EntriesList.SelectedItems.Clear();
        foreach (var item in ViewModel.Items)
        {
            if (!item.IsParent && !current.Contains(item))
                EntriesList.SelectedItems.Add(item);
        }
    }

    public async Task DeleteSelectedAsync()
    {
        var targets = ViewModel.Selection.Where(i => !i.IsParent && !i.IsDrive).ToList();
        if (targets.Count == 0)
            return;

        var what = targets.Count == 1 ? $"\"{targets[0].Name}\"" : $"{targets.Count:N0} öğe";
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Diskten kalıcı olarak silinsin mi?",
            Content = $"{what} kalıcı olarak silinecek. Bu işlem geri alınamaz.",
            PrimaryButtonText = "Sil",
            CloseButtonText = "Vazgeç",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await Dialogs.ShowAsync(dialog) != ContentDialogResult.Primary)
            return;

        var errors = new List<string>();
        foreach (var item in targets)
        {
            try
            {
                if (item.IsFolder)
                    Directory.Delete(item.FullPath, recursive: true);
                else
                    File.Delete(item.FullPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{item.Name}: {ex.Message}");
            }
        }
        ViewModel.Refresh();
        if (errors.Count > 0)
        {
            await Dialogs.ShowAsync(new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Bazı öğeler silinemedi",
                Content = string.Join("\n", errors.Take(6)),
                CloseButtonText = "Tamam",
            });
        }
    }

    public async Task ShowPropertiesAsync()
    {
        var item = ViewModel.Selection.FirstOrDefault(i => !i.IsParent);
        var title = item?.Name ?? ViewModel.CurrentTitle;
        var path = item?.FullPath ?? ViewModel.CurrentPath;
        var rows = new List<(string Label, string Value)>
        {
            ("Konum", string.IsNullOrEmpty(path) ? "Bu Bilgisayar" : path),
        };
        if (item is not null)
        {
            rows.Add(("Tür", item.TypeText));
            if (item.IsFile)
                rows.Add(("Boyut", $"{ByteSize.Format(item.Size)} ({item.Size:N0} bayt)"));
            if (item.Modified is { } dt)
                rows.Add(("Değiştirme tarihi", dt.LocalDateTime.ToString("f")));
        }
        else
        {
            rows.Add(("Özet", ViewModel.Status));
            if (!string.IsNullOrEmpty(ViewModel.Summary))
                rows.Add(("Disk", ViewModel.Summary));
        }

        var table = new Grid { ColumnSpacing = 16, RowSpacing = 6, MinWidth = 300 };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var labelStyle = (Style)Application.Current.Resources["NoteLineStyle"];
        for (var i = 0; i < rows.Count; i++)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var left = new TextBlock { Text = rows[i].Label, Style = labelStyle };
            var right = new TextBlock { Text = rows[i].Value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Grid.SetRow(left, i);
            Grid.SetRow(right, i);
            Grid.SetColumn(right, 1);
            table.Children.Add(left);
            table.Children.Add(right);
        }

        await Dialogs.ShowAsync(new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = table,
            CloseButtonText = "Tamam",
        });
    }

    // --- Gezinme ----------------------------------------------------------------------------------

    private void OnBack(object sender, RoutedEventArgs e) { ViewModel.GoBack(); FocusList(); }
    private void OnForward(object sender, RoutedEventArgs e) { ViewModel.GoForward(); FocusList(); }
    private void OnUp(object sender, RoutedEventArgs e) { ViewModel.GoUp(); FocusList(); }

    private void OnBackAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; ViewModel.GoBack(); FocusList(); }
    private void OnForwardAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; ViewModel.GoForward(); FocusList(); }
    private void OnUpAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; ViewModel.GoUp(); FocusList(); }
    private void OnRefreshAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; ViewModel.RefreshPlaces(); ViewModel.Refresh(); }
    private void OnFocusFilter(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; FilterBox.Focus(FocusState.Programmatic); }

    private void OnAnyPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsXButton1Pressed) { ViewModel.GoBack(); FocusList(); }
        else if (props.IsXButton2Pressed) { ViewModel.GoForward(); FocusList(); }
    }

    private void OnPlacesMenuOpening(object? sender, object e)
    {
        ViewModel.RefreshPlaces();
        PlacesMenu.Items.Clear();
        foreach (var place in ViewModel.Places)
        {
            var item = new MenuFlyoutItem { Text = place.Label, Icon = new FontIcon { Glyph = place.Glyph } };
            var target = place.Path;
            item.Click += (_, _) => { ViewModel.Navigate(target); FocusList(); };
            PlacesMenu.Items.Add(item);
        }
    }

    private void OnPlaceClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is QuickPlace place)
        {
            ViewModel.Navigate(place.Path);
            FocusList();
        }
    }

    private void OnAddressGotFocus(object sender, RoutedEventArgs e) => AddressBox.SelectAll();

    private void OnAddressKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            var typed = AddressBox.Text.Trim();
            if (typed.Equals("Bu Bilgisayar", StringComparison.CurrentCultureIgnoreCase))
                ViewModel.Navigate("");
            else if (File.Exists(typed) && DiskItem.IsOpenableArchive(typed))
                ArchiveOpenRequested?.Invoke(typed);
            else
                ViewModel.Navigate(typed);
            FocusList();
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.AddressText = string.IsNullOrEmpty(ViewModel.CurrentPath) ? "Bu Bilgisayar" : ViewModel.CurrentPath;
            FocusList();
        }
    }

    private void OnFilterTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.SuggestionChosen)
            ViewModel.FilterText = sender.Text;
    }

    private void OnFilterKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape)
            return;
        e.Handled = true;
        FilterBox.Text = "";
        ViewModel.FilterText = "";
        FocusList();
    }

    // --- Liste ------------------------------------------------------------------------------------

    private void OnSortClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<SortColumn>(tag, out var column))
            ViewModel.SortBy(column);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Select(EntriesList.SelectedItems.OfType<DiskItem>().ToList());

    private void OnListTapped(object sender, TappedRoutedEventArgs e)
    {
        if (FindParent<ListViewItem>(e.OriginalSource as DependencyObject) is null)
            EntriesList.SelectedItem = null;
    }

    private void OnItemDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is DiskItem item)
            Activate(item);
    }

    private async void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter when EntriesList.SelectedItem is DiskItem item:
                e.Handled = true;
                Activate(item);
                break;
            case VirtualKey.Back:
                e.Handled = true;
                ViewModel.GoUp();
                FocusList();
                break;
            case VirtualKey.Delete when ViewModel.HasActionableSelection:
                e.Handled = true;
                await DeleteSelectedAsync();
                break;
        }
    }

    private void Activate(DiskItem item)
    {
        if (item.IsParent)
        {
            ViewModel.GoUp();
            FocusList();
            return;
        }
        if (item.IsFolder || item.IsDrive)
        {
            ViewModel.Navigate(item.FullPath);
            FocusList();
            return;
        }
        if (item.IsArchive)
        {
            ArchiveOpenRequested?.Invoke(item.FullPath);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
        }
    }

    // --- Sağ tık menüsü ---------------------------------------------------------------------------

    private MenuFlyout BuildContextMenu()
    {
        var menu = new MenuFlyout();
        _openItem = Item("Aç", "Enter", (_, _) => { if (EntriesList.SelectedItem is DiskItem item) Activate(item); });
        _compressItem = Item("Arşive ekle…", "Alt+A", (_, _) => CompressRequested?.Invoke(ViewModel.SelectedPaths));
        _archiveSep = new MenuFlyoutSeparator();
        _extractHereItem = Item("Buraya çıkar", "Ctrl+E", (_, _) => { if (ViewModel.SelectedArchivePath is { } p) ExtractHereRequested?.Invoke(p); });
        _extractToItem = Item("Başka klasöre çıkar…", "Alt+E", (_, _) => { if (ViewModel.SelectedArchivePath is { } p) ExtractToRequested?.Invoke(p); });
        _testItem = Item("Arşivi test et", "Alt+T", (_, _) => { if (ViewModel.SelectedArchivePath is { } p) TestRequested?.Invoke(p); });
        _deleteItem = Item("Sil", "Del", async (_, _) => await DeleteSelectedAsync());

        menu.Items.Add(_openItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(_compressItem);
        menu.Items.Add(_archiveSep);
        menu.Items.Add(_extractHereItem);
        menu.Items.Add(_extractToItem);
        menu.Items.Add(_testItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(_deleteItem);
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

    private void OnListContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        args.Handled = true;
        var hasPoint = args.TryGetPosition(EntriesList, out var point);
        if (FindParent<ListViewItem>(args.OriginalSource as DependencyObject) is { } container)
        {
            if (EntriesList.ItemFromContainer(container) is DiskItem item && !EntriesList.SelectedItems.Contains(item))
                EntriesList.SelectedItem = item;
        }
        if (EntriesList.SelectedItems.Count == 0 || (EntriesList.SelectedItems.Count == 1 && ((DiskItem)EntriesList.SelectedItems[0]).IsParent))
            return;

        var isArchive = ViewModel.HasSingleArchiveSelected;
        _openItem.IsEnabled = EntriesList.SelectedItems.Count == 1;
        _compressItem.IsEnabled = ViewModel.HasActionableSelection;
        _archiveSep.Visibility = _extractHereItem.Visibility = _extractToItem.Visibility = _testItem.Visibility =
            isArchive ? Visibility.Visible : Visibility.Collapsed;
        _deleteItem.IsEnabled = ViewModel.HasActionableSelection;

        if (hasPoint)
            _itemMenu.ShowAt(EntriesList, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = point });
        else if (EntriesList.ContainerFromItem(EntriesList.SelectedItem) is FrameworkElement row)
            _itemMenu.ShowAt(row);
    }

    // --- Yerleşim ve sütunlar ---------------------------------------------------------------------

    public void ApplyLayout()
    {
        var settings = SettingsStore.Current;
        var compact = settings.Density == UiDensity.Compact;
        var resources = Application.Current.Resources;

        NavBarRow.Height = new GridLength(compact ? 36 : 40);
        HeaderRow.Height = new GridLength(compact ? 26 : 28);
        StatusBarRow.Height = new GridLength(compact ? 24 : 28);

        var iconStyle = (Style)resources[compact ? "CompactIconButtonStyle" : "IconButtonStyle"];
        BackButton.Style = iconStyle;
        ForwardButton.Style = iconStyle;
        UpButton.Style = iconStyle;

        FilterBox.TextBoxStyle = (Style)resources[compact ? "CompactSearchTextBoxStyle" : "NormalSearchTextBoxStyle"];
        EntriesList.ItemContainerStyle = (Style)resources[compact ? "CompactRowStyle" : "NormalRowStyle"];
        PlacesList.ItemContainerStyle = (Style)resources[compact ? "CompactFolderRowStyle" : "NormalFolderRowStyle"];

        LayOutTree();
        UpdateColumns(ListPane.ActualWidth);
    }

    private void LayOutTree()
    {
        var settings = SettingsStore.Current;
        var width = Math.Clamp(settings.TreeWidth, MinTreeWidth, MaxTreeWidth);
        var total = Root.ActualWidth;
        var visible = settings.ShowFolderTree && (total <= 0 || total - width >= MinListWidth);
        TreeColumn.Width = new GridLength(visible ? width : 0);
        PlacesList.Visibility = TreeSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SearchColumn.Width = new GridLength(total is > 0 and < 700 ? 140 : 200);
    }

    private void OnBodySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width)
            LayOutTree();
    }

    private void OnTreeSplitterDragged(double delta) => TreeColumn.Width = new GridLength(
        Math.Clamp(TreeColumn.Width.Value + delta, MinTreeWidth, Math.Clamp(Root.ActualWidth - MinListWidth, MinTreeWidth, MaxTreeWidth)));

    private void WireColumnSplitters()
    {
        foreach (var handle in HeaderGrid.Children.OfType<SplitterHandle>())
        {
            var index = Grid.GetColumn(handle) - 1;
            handle.Dragged += delta => ResizeColumn(index, delta);
        }
    }

    private void OnListPaneSizeChanged(object sender, SizeChangedEventArgs e) => UpdateColumns(e.NewSize.Width);

    private void UpdateColumns(double listWidth)
    {
        if (listWidth <= 0)
            return;
        double[] defaults = [132, 148, 92];
        double[] mins = [80, 64, 64];
        var available = listWidth - 20 - MinNameWidth;
        var widths = new double[3];
        // Öncelik: Boyut (2), Tarih (0), Tür (1)
        foreach (var idx in new[] { 2, 0, 1 })
        {
            var w = Math.Max(mins[idx], _columnWidths[idx] > 0 ? _columnWidths[idx] : defaults[idx]);
            if (available < w)
                continue;
            widths[idx] = w;
            available -= w;
        }
        SetColumns(widths);
    }

    private void ResizeColumn(int right, double delta)
    {
        double[] mins = [80, 64, 64];
        var left = right - 1;
        while (left >= 0 && _columnWidths[left] == 0)
            left--;
        var leftSpare = left < 0 ? HeaderGrid.ColumnDefinitions[0].ActualWidth - MinNameWidth : _columnWidths[left] - mins[left];
        var rightSpare = _columnWidths[right] - mins[right];
        delta = Math.Clamp(delta, -Math.Max(0, leftSpare), Math.Max(0, rightSpare));
        if (delta == 0)
            return;
        double[] widths = [.. _columnWidths];
        widths[right] -= delta;
        if (left >= 0)
            widths[left] += delta;
        SetColumns(widths);
    }

    private void SetColumns(double[] widths)
    {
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
            foreach (var w in _columnWidths)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            return;
        }
        for (var i = 0; i < _columnWidths.Length; i++)
        {
            if (grid.ColumnDefinitions[i + 1].Width.Value != _columnWidths[i])
                grid.ColumnDefinitions[i + 1].Width = new GridLength(_columnWidths[i]);
        }
    }

    private static T? FindParent<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null and not T)
            element = VisualTreeHelper.GetParent(element);
        return element as T;
    }
}
