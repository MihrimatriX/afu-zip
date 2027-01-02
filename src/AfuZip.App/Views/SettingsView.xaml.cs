using System.Diagnostics;
using System.Reflection;
using AfuZip.App.Services;
using AfuZip.Core;
using AfuZip.Engine.SevenZip;
using AfuZip.Engine.Zpaq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AfuZip.App.Views;

/// <summary>Ayarlar sekmesi. Her değişiklik anında kaydedilir; görünüm ayarları açık pencerelere hemen uygulanır.</summary>
public sealed partial class SettingsView : UserControl
{
    private readonly SevenZipEngine _engine;
    private readonly ZpaqEngine? _zpaq;
    private bool _syncing;

    public SettingsView(SevenZipEngine engine, ZpaqEngine? zpaq = null)
    {
        _engine = engine;
        _zpaq = zpaq;
        InitializeComponent();

        var s = SettingsStore.Current;
        SyncAppearance();
        foreach (var preset in CompressionPreset.All)
            PresetBox.Items.Add(preset.DisplayName);
        PresetBox.SelectedIndex = Math.Max(0, CompressionPreset.All.ToList().FindIndex(p => p.Id == s.DefaultPreset));
        ShowPreset();
        OpenCreatedToggle.IsOn = s.OpenArchiveWhenCreated;
        ExtractFolderToggle.IsOn = s.ExtractHere == ExtractHereMode.AlwaysFolder;
        RevealToggle.IsOn = s.RevealAfterExtract;
        ShellToggle.IsOn = ShellIntegration.IsRegistered;
        NotifyToggle.IsOn = s.Notifications;
        ShowEngine();
        VersionText.Text = $"AFU Zip {Version}";
        if (AppIcon.PngPath is { } png)
            AboutIcon.Source = new BitmapImage(new Uri(png));

        // Olaylar ilk değerler atandıktan sonra bağlanır; yoksa açılışta her biri "değişti" sayılırdı.
        ThemeBox.SelectionChanged += (_, _) =>
        {
            if (!_syncing && ThemeBox.SelectedIndex >= 0)
                SettingsStore.Update(x => x.Theme = (ThemeChoice)ThemeBox.SelectedIndex);
        };
        DensityBox.SelectionChanged += (_, _) =>
        {
            if (!_syncing && DensityBox.SelectedIndex >= 0)
                SettingsStore.Update(x => x.Density = (UiDensity)DensityBox.SelectedIndex);
        };
        TreeToggle.Toggled += (_, _) =>
        {
            if (!_syncing)
                SettingsStore.Update(x => x.ShowFolderTree = TreeToggle.IsOn);
        };
        PresetBox.SelectionChanged += (_, _) =>
        {
            SettingsStore.Update(x => x.DefaultPreset = SelectedPreset.Id, notify: false);
            ShowPreset();
        };
        OpenCreatedToggle.Toggled += (_, _) => SettingsStore.Update(x => x.OpenArchiveWhenCreated = OpenCreatedToggle.IsOn, notify: false);
        ExtractFolderToggle.Toggled += (_, _) => SettingsStore.Update(
            x => x.ExtractHere = ExtractFolderToggle.IsOn ? ExtractHereMode.AlwaysFolder : ExtractHereMode.Smart, notify: false);
        RevealToggle.Toggled += (_, _) => SettingsStore.Update(x => x.RevealAfterExtract = RevealToggle.IsOn, notify: false);
        NotifyToggle.Toggled += (_, _) => SettingsStore.Update(x => x.Notifications = NotifyToggle.IsOn, notify: false);
        ShellToggle.Toggled += OnShellToggled;
        DefaultAppsButton.Click += async (_, _) =>
        {
            if (!ShellIntegration.IsRegistered)
                ShellToggle.IsOn = true;
            await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:defaultapps?registeredAppUser=AFU%20Zip"));
        };
        LogFolderButton.Click += (_, _) =>
        {
            Directory.CreateDirectory(AppLog.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppLog.Folder}\"") { UseShellExecute = true });
        };

        Loaded += (_, _) =>
        {
            SyncAppearance();
            SettingsStore.Changed += SyncAppearance;
        };
        Unloaded += (_, _) => SettingsStore.Changed -= SyncAppearance;
    }

    private void SyncAppearance()
    {
        var s = SettingsStore.Current;
        _syncing = true;
        ThemeBox.SelectedIndex = (int)s.Theme;
        DensityBox.SelectedIndex = (int)s.Density;
        TreeToggle.IsOn = s.ShowFolderTree;
        _syncing = false;
    }

    private static string Version =>
        typeof(SettingsView).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(SettingsView).Assembly.GetName().Version?.ToString(3) ?? "";

    private CompressionPreset SelectedPreset => CompressionPreset.All[Math.Max(0, PresetBox.SelectedIndex)];

    private void ShowPreset() => PresetText.Text = SelectedPreset.Description;

    private void ShowEngine()
    {
        var zpaqNote = _zpaq?.IsAvailable == true ? " · ZPAQ (zpaqfranz)" : "";
        EngineText.Text = !_engine.IsAvailable
            ? $"Arşiv motoru (7z.dll) eksik: yalnızca zip, tar ve tar.gz açılıp oluşturulabilir{zpaqNote}."
            : _engine.HasZstd
                ? $"Motorlar: 7-Zip, 7-Zip ZS (Zstandard, Brotli, LZ4, LZ5, Lizard, FLZMA2){zpaqNote}. {_engine.Formats.Count} biçim açar, {_engine.Formats.Count(f => f.CanUpdate) + (_zpaq?.IsAvailable == true ? 1 : 0)} biçimde yazar."
                : $"Ek motor (7z-zs.dll) eksik: Zstandard, Brotli, LZ4 ve Fast LZMA2 kullanılamaz{zpaqNote}.";
    }

    private void OnShellToggled(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ShellToggle.IsOn)
            {
                Show(InfoBarSeverity.Success, ShellIntegration.RegisteredMessage(ShellIntegration.Register()));
            }
            else
            {
                ShellIntegration.Unregister();
                Show(InfoBarSeverity.Success, "Sağ tık menüsünden kaldırıldı.");
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            AppLog.Error("Kabuk kaydı", ex);
            Show(InfoBarSeverity.Error, $"Kayıt defterine yazılamadı: {ex.Message}");
        }
    }

    private void Show(InfoBarSeverity severity, string message)
    {
        Notice.Severity = severity;
        Notice.Message = message;
        Notice.IsOpen = true;
    }
}
