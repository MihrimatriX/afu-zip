using AfuZip.App.Services;
using AfuZip.App.ViewModels;
using AfuZip.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace AfuZip.App.Views;

/// <summary>"Arşiv oluştur" diyaloğunun içeriği. Diyaloğun kendisi <see cref="ShowAsync"/> ile kurulur.</summary>
public sealed partial class CreateArchivePanel : UserControl
{
    private const double PreferredWidth = 600; // 7-Zip / WinRAR tarzı 2 sütunlu doğrudan yerleşim

    private readonly Func<nint> _windowHandle;

    public CreateArchivePanel(CreateArchiveViewModel viewModel, Func<nint> windowHandle)
    {
        ViewModel = viewModel;
        _windowHandle = windowHandle;
        InitializeComponent();
    }

    public CreateArchiveViewModel ViewModel { get; }

    /// <returns>Kullanıcı "Oluştur" dediyse istek; vazgeçtiyse null.</returns>
    public static async Task<CreateRequest?> ShowAsync(XamlRoot root, Func<nint> windowHandle, CreateArchiveViewModel viewModel)
    {
        var panel = new CreateArchivePanel(viewModel, windowHandle);
        // Dar ya da kısa pencerede diyalog taşmaz; içerik gerekiyorsa kendi içinde kayar.
        void Fit()
        {
            panel.Width = Math.Clamp(root.Size.Width - 64, 320, PreferredWidth);
            panel.Scroller.MaxHeight = Math.Clamp(root.Size.Height - 180, 220, 580);
        }
        void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Fit();
        Fit();
        root.Changed += OnRootChanged;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Arşive ekle",
            Content = panel,
            PrimaryButtonText = "Oluştur",
            CloseButtonText = "Vazgeç",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = viewModel.IsValid,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 680.0;
        dialog.Resources["ContentDialogPadding"] = new Thickness(18, 14, 18, 14);
        // Dosyalar belliyse geriye kalan tek soru ad (yazmaya başlamak yeter); değilse önce dosya eklenir.
        dialog.Opened += (_, _) =>
        {
            if (viewModel.HasSources)
            {
                panel.NameBox.Focus(FocusState.Programmatic);
                panel.NameBox.SelectAll();
            }
            else
            {
                panel.AddFilesButton.Focus(FocusState.Programmatic);
            }
        };
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CreateArchiveViewModel.IsValid))
                dialog.IsPrimaryButtonEnabled = viewModel.IsValid;
        };

        try
        {
            return await Dialogs.ShowAsync(dialog) == ContentDialogResult.Primary ? viewModel.BuildRequest() : null;
        }
        finally
        {
            root.Changed -= OnRootChanged;
        }
    }

    private async void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle());
        picker.FileTypeFilter.Add("*");
        foreach (var file in await picker.PickMultipleFilesAsync())
            ViewModel.AddSource(file.Path);
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle());
        picker.FileTypeFilter.Add("*");
        if (await picker.PickSingleFolderAsync() is { } folder)
            ViewModel.AddSource(folder.Path);
    }

    private void OnRemoveSource(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is SourceRow row)
            ViewModel.Sources.Remove(row);
    }

    private void OnSourcesDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Listeye ekle";
        e.Handled = true;
    }

    private async void OnSourcesDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        try
        {
            foreach (var item in await e.DataView.GetStorageItemsAsync())
            {
                if (!string.IsNullOrEmpty(item.Path))
                    ViewModel.AddSource(item.Path);
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnUseFreeName(object sender, RoutedEventArgs e)
    {
        ViewModel.UseFreeName();
        NameBox.Focus(FocusState.Programmatic);
    }

    private async void OnBrowseTarget(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle());
        picker.FileTypeFilter.Add("*");
        if (await picker.PickSingleFolderAsync() is { } folder)
            ViewModel.TargetFolder = folder.Path;
    }
}
