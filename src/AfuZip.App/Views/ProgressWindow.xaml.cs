using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using AfuZip.App.Services;
using AfuZip.App.ViewModels;
using AfuZip.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AfuZip.App.Views;

/// <summary>
/// Sağ tık işleri için küçük pencere. İşler başarıyla bitince bildirim gösterip kendiliğinden kapanır;
/// bir iş başarısız olursa hata okunabilsin diye açık kalır.
/// </summary>
public sealed partial class ProgressWindow : Window
{
    private const int WindowWidth = 560;
    private bool _closeConfirmed;
    private bool _dialogRoom;
    private bool _closed;

    public ProgressWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsResizable = false;
        }
        AppIcon.Apply(AppWindow);
        if (AppIcon.SmallPngPath is { } png)
            TitleIcon.Source = new BitmapImage(new Uri(png));
        WindowTheme.Apply(this);

        AppWindow.Closing += OnClosing;
        Dialogs.Closed += OnDialogClosed;
        Closed += (_, _) =>
        {
            _closed = true;
            Dialogs.Closed -= OnDialogClosed;
        };
        Resize();
        CenterOnScreen();
    }

    public ObservableCollection<ShellJob> Jobs { get; } = [];

    public nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    /// <summary>Parola ya da onay sorulacak: pencere, diyalog kapanana kadar onun sığacağı boydadır.</summary>
    public void MakeRoomForDialog()
    {
        if (_dialogRoom)
            return;
        _dialogRoom = true;
        Resize();
    }

    private async void OnDialogClosed(XamlRoot root)
    {
        if (root != Content?.XamlRoot)
            return;
        _dialogRoom = false;
        // Yanlış parola hemen yeniden sorulur; pencere arada küçülüp büyümesin.
        await Task.Delay(400);
        if (!_dialogRoom && !_closed)
            Resize();
    }

    public bool HasActiveJobs => Jobs.Any(j => j.Task.IsActive);

    public void Add(ShellJob job)
    {
        Jobs.Add(job);
        job.Task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ArchiveTask.State))
                OnJobStateChanged(job);
        };
        UpdateSummary();
        Resize();
    }

    private async void OnJobStateChanged(ShellJob job)
    {
        UpdateSummary();
        switch (job.Task.State)
        {
            case ArchiveTaskState.Completed when job.Notify:
                Notifications.Show($"{job.Subject} {job.Verb}", job.Task.Message ?? "", job.RevealPath);
                break;
            case ArchiveTaskState.Failed when job.Notify:
                Notifications.Show($"{job.Subject} tamamlanamadı", job.Task.Message ?? "", isError: true);
                break;
            case ArchiveTaskState.Completed or ArchiveTaskState.Failed:
                break;
            default:
                return;
        }

        // Hata gözden kaçmasın: pencere (arkada ya da simge durumundaysa) öne gelir ve kutuya yer açar.
        if (job.IsFailed)
        {
            Resize();
            if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
                presenter.Restore();
            Activate();
            return;
        }

        // Hepsi başarıyla bittiyse kısa bir an %100'ü gösterip kapan; arada yeni iş gelirse açık kal.
        if (Jobs.All(j => j.Task.State is ArchiveTaskState.Completed or ArchiveTaskState.Canceled))
        {
            var count = Jobs.Count;
            await Task.Delay(1500);
            if (Jobs.Count == count && !HasActiveJobs && Jobs.All(j => j.Task.State != ArchiveTaskState.Failed))
            {
                _closeConfirmed = true;
                Close();
            }
        }
    }

    private void UpdateSummary()
    {
        var active = Jobs.Count(j => j.Task.IsActive);
        var failed = Jobs.Count(j => j.Task.State == ArchiveTaskState.Failed);
        Footer.Visibility = Jobs.Count > 1 || failed > 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = active > 0
            ? $"{active:N0} iş sürüyor"
            : Jobs.Count == 1 ? "" : failed > 0 ? $"{failed:N0} iş tamamlanamadı" : "Hepsi tamamlandı";
    }

    private void OnReveal(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is ShellJob { RevealPath: { } path })
            Notifications.Reveal(path);
    }

    private void OnPause(object sender, RoutedEventArgs e) => (((FrameworkElement)sender).Tag as ShellJob)?.Task.Pause();

    private void OnResume(object sender, RoutedEventArgs e) => (((FrameworkElement)sender).Tag as ShellJob)?.Task.Resume();

    private void OnCancel(object sender, RoutedEventArgs e) => (((FrameworkElement)sender).Tag as ShellJob)?.Task.Cancel();

    private async void OnClose(object sender, RoutedEventArgs e)
    {
        if (await ConfirmCloseAsync())
            Close();
    }

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closeConfirmed || !HasActiveJobs)
            return;
        args.Cancel = true;
        if (await ConfirmCloseAsync())
            Close();
    }

    /// <summary>Süren iş varsa sorar; onaylanırsa işleri iptal eder ve yarım dosyalar silinene kadar bekler.</summary>
    private async Task<bool> ConfirmCloseAsync()
    {
        if (HasActiveJobs)
        {
            MakeRoomForDialog();
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = Jobs.Count(j => j.Task.IsActive) == 1 ? "İş iptal edilsin mi?" : "İşler iptal edilsin mi?",
                Content = "Yarım kalan dosyalar silinir.",
                PrimaryButtonText = "İptal et",
                CloseButtonText = "Devam etsin",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await Dialogs.ShowAsync(dialog) != ContentDialogResult.Primary)
                return false;

            var active = Jobs.Where(j => j.Task.IsActive).Select(j => j.Task).ToList();
            foreach (var task in active)
                task.Cancel();
            try
            {
                await Task.WhenAll(active.Select(t => t.Completion)).WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
            }
        }
        _closeConfirmed = true;
        return true;
    }

    private void Resize()
    {
        var scale = GetDpiForWindow(Handle) / 96.0;
        // Başlık + işler (dörtten sonrası kaydırılır) + hata kutuları + alt satır.
        var height = 52 + 118 * Math.Clamp(Jobs.Count, 1, 4) + 104 * Math.Min(Jobs.Count(j => j.IsFailed), 2)
                     + (Footer.Visibility == Visibility.Visible ? 56 : 0);
        if (_dialogRoom)
            height = Math.Max(400, height);
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(WindowWidth * scale), (int)(height * scale)));
    }

    private void CenterOnScreen()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var size = AppWindow.Size;
        AppWindow.Move(new Windows.Graphics.PointInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2));
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
}
