using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using AfuZip.App.Services;
using AfuZip.App.ViewModels;
using AfuZip.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AfuZip.App.Views;

/// <summary>
/// Süren işler: ne yapılıyor, hangi dosyada, ne kadar kaldı. İşler başarıyla bitince bildirim gösterip kendiliğinden kapanır;
/// bir iş başarısız olursa hata okunabilsin diye açık kalır.
/// </summary>
public sealed partial class ProgressWindow : Window
{
    private const int WindowWidth = 480;
    private const double MaxListHeight = 520; // sonrası kaydırılır
    private bool _closeConfirmed;
    private bool _dialogRoom;
    private bool _closed;

    public ProgressWindow()
    {
        InitializeComponent();
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsResizable = false;
        }
        AppIcon.Apply(AppWindow);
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
            else if (e.PropertyName == nameof(ArchiveTask.PercentText))
                UpdateTitle();
        };
        UpdateSummary();
        UpdateTitle();
    }

    /// <summary>Görev çubuğunda ve Alt+Tab'da da okunur: "%42 · proje.7z", birden çok işte "%42 · 3 iş".</summary>
    private void UpdateTitle()
    {
        if (_closed)
            return;
        var active = Jobs.Where(j => j.Task.IsActive).ToList();
        var what = active.Count > 1 ? $"{active.Count:N0} iş" : (active.FirstOrDefault() ?? Jobs[^1]).Subject;
        var percent = active.FirstOrDefault(j => j.Task.State != ArchiveTaskState.Queued)?.Task.PercentText;
        Title = string.IsNullOrEmpty(percent) ? what : $"{percent} · {what}";
    }

    private async void OnJobStateChanged(ShellJob job)
    {
        UpdateSummary();
        UpdateTitle();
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

        // Hata gözden kaçmasın: pencere arkada ya da simge durumundaysa öne gelir.
        if (job.IsFailed)
        {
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

    private void OnPause(object sender, RoutedEventArgs e)
    {
        (((FrameworkElement)sender).Tag as ShellJob)?.Task.Pause();
        FocusCounterpart(sender);
    }

    private void OnResume(object sender, RoutedEventArgs e)
    {
        (((FrameworkElement)sender).Tag as ShellJob)?.Task.Resume();
        FocusCounterpart(sender);
    }

    /// <summary>
    /// Basılan düğme kaybolunca odak yerine gelen düğmeye geçer (Duraklat ↔ Devam et). Yoksa sıradaki "İptal et"e
    /// kaçar ve boşluk tuşuna bir kez daha basmak işi iptal ederdi.
    /// </summary>
    private void FocusCounterpart(object sender)
    {
        var button = (Button)sender;
        var state = button.FocusState == FocusState.Unfocused ? FocusState.Programmatic : button.FocusState;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (button.Parent is Panel panel && panel.Children.OfType<Button>().FirstOrDefault(b => b.Visibility == Visibility.Visible) is { } next)
                next.Focus(state);
        });
    }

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

    private void OnContentSizeChanged(object sender, SizeChangedEventArgs e) => Resize();

    /// <summary>Pencere içeriği kadardır: hata kutusu, yeni iş ya da büyük yazı boyutu gelince kendisi büyür.</summary>
    private void Resize()
    {
        if (_closed)
            return;
        var scale = GetDpiForWindow(Handle) / 96.0;
        // İçerik henüz ölçülmediyse (pencere yeni açılıyor) tek işin boyu.
        var height = Math.Min(JobList.ActualHeight > 0 ? JobList.ActualHeight : 128, MaxListHeight)
                     + (Footer.Visibility == Visibility.Visible ? Footer.ActualHeight : 0);
        if (_dialogRoom)
            height = Math.Max(400, height);
        AppWindow.ResizeClient(new Windows.Graphics.SizeInt32((int)(WindowWidth * scale), (int)Math.Ceiling(height * scale)));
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
