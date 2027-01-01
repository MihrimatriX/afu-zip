using System.Collections.Concurrent;
using AfuZip.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AfuZip.App.Services;

/// <summary>
/// Parolayı ContentDialog ile sorar. Motor callback'leri arka plan thread'inde bekler; diyalog UI thread'inde
/// açılır. Aynı anda yalnızca bir ContentDialog açılabildiği için istekler sıraya alınır.
/// Doğru parola oturum boyunca arşiv yolu başına hatırlanır; motor reddederse bir sonraki istekte tekrar sorulur.
/// </summary>
public sealed class UiPasswordProvider : IPasswordProvider
{
    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _rejected = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private int _rejections;
    private DispatcherQueue? _dispatcher;
    private Func<Task<XamlRoot?>>? _xamlRoot;

    public void Attach(DispatcherQueue dispatcher, Func<Task<XamlRoot?>> xamlRoot)
    {
        _dispatcher = dispatcher;
        _xamlRoot = xamlRoot;
    }

    public async ValueTask<string?> GetPasswordAsync(string archivePath, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(archivePath, out var cached))
            return cached;
        if (_dispatcher is null)
            return null;

        await _dialogGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Beklerken başka bir görev aynı arşiv için parolayı almış olabilir.
            if (_cache.TryGetValue(archivePath, out cached))
                return cached;

            var wasRejected = _rejected.TryRemove(archivePath, out _);
            var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var queued = _dispatcher.TryEnqueue(async () =>
            {
                try
                {
                    answer.TrySetResult(await ShowDialogAsync(archivePath, wasRejected));
                }
                catch (Exception ex)
                {
                    answer.TrySetException(ex);
                }
            });
            if (!queued)
                return null;

            var password = await answer.Task.WaitAsync(ct).ConfigureAwait(false);
            if (password is not null)
                _cache[archivePath] = password;
            return password;
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    public void OnPasswordRejected(string archivePath)
    {
        _cache.TryRemove(archivePath, out _);
        _rejected[archivePath] = true;
        Interlocked.Increment(ref _rejections);
    }

    /// <summary>Parola yanlışsa kullanıcıya yeniden sorarak <paramref name="work"/> işini tekrarlar.</summary>
    public Task<T> RetryAsync<T>(Func<Task<T>> work, Func<T, bool>? nothingDone = null) =>
        PasswordRetry.RunAsync(() => Volatile.Read(ref _rejections), work, nothingDone);

    private async Task<string?> ShowDialogAsync(string archivePath, bool wasRejected)
    {
        if (_xamlRoot is null || await _xamlRoot() is not { } root)
            return null;

        var box = new PasswordBox { Header = "Parola", PasswordRevealMode = PasswordRevealMode.Peek };
        var panel = new StackPanel { Spacing = 8, MinWidth = 300 };
        if (wasRejected)
        {
            panel.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Error,
                Title = "Parola yanlış",
                Message = "Tekrar deneyin.",
            });
        }
        panel.Children.Add(new TextBlock
        {
            Text = $"\"{Path.GetFileName(archivePath)}\" parola ile korunuyor.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(box);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Parolayı girin",
            Content = panel,
            PrimaryButtonText = "Devam et",
            CloseButtonText = "Vazgeç",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        dialog.Resources["ContentDialogPadding"] = new Thickness(18, 16, 18, 16);
        box.PasswordChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Password.Length > 0;
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);

        var result = await Dialogs.ShowAsync(dialog);
        return result == ContentDialogResult.Primary ? box.Password : null;
    }
}
