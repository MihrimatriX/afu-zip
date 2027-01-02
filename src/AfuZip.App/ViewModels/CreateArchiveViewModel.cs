using System.Collections.ObjectModel;
using AfuZip.App.Services;
using AfuZip.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace AfuZip.App.ViewModels;

/// <summary>Sıkıştırılacak bir dosya ya da klasör.</summary>
public sealed record SourceRow(string FullPath)
{
    public bool IsFolder { get; } = Directory.Exists(FullPath);
    public string Name => Path.GetFileName(Path.TrimEndingDirectorySeparator(FullPath)) is { Length: > 0 } name ? name : FullPath;
    public string Folder => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(FullPath)) ?? "";
    public ImageSource? Icon => IsFolder ? FileIcons.Folder : FileIcons.For(Name);
    public string RemoveLabel => $"{Name}: listeden çıkar";
    public override string ToString() => Name;
}

/// <summary>"Sıkıştırma" listesindeki bir seçenek: adı ve seçili dosyalarla tahminî boyutu ve süresi.</summary>
/// <param name="effective">Kurulu motorların gerçekten yazacağı ayarlar (ek motor yoksa ZSTD ve Fast LZMA2 yerine LZMA2).</param>
public sealed class PresetOption(CompressionPreset preset, CompressionPreset effective) : ObservableObject
{
    private string _estimate = "";

    public CompressionPreset Preset => preset;
    public CompressionPreset Effective => effective;
    public string Name => Preset.DisplayName;
    public string Description => Preset.Description;

    /// <summary>"≈ 122 MB · 12 sn"; dosya eklenmediyse boş.</summary>
    public string Estimate { get => _estimate; set => SetProperty(ref _estimate, value); }

    /// <summary>Ekran okuyucu seçeneğin adını buradan alır.</summary>
    public override string ToString() => Name;
}

/// <summary>Biçim seçeneği ve o biçimde kullanılabilen yöntemler.</summary>
public sealed record FormatOption(string Label, string Extension, ArchiveFormat Format, bool TarWrapped,
    IReadOnlyList<CompressionMethod> Methods)
{
    public bool CanEncrypt => Format is ArchiveFormat.SevenZip or ArchiveFormat.Zip or ArchiveFormat.Zpaq && !TarWrapped;
    public bool CanEncryptHeaders => Format == ArchiveFormat.SevenZip;
    public bool AlwaysEncryptsHeaders => Format == ArchiveFormat.Zpaq;
    public bool CanSolid => Format == ArchiveFormat.SevenZip;
    public bool HasLevels => Format != ArchiveFormat.Tar && Methods.Any(m => m.MaxLevel > 0);
    public override string ToString() => Label;
}

/// <summary>Sözlük seçeneği; <paramref name="Bytes"/> null: seviyenin kendi sözlüğü.</summary>
public sealed record SizeOption(string Label, long? Bytes)
{
    public override string ToString() => Label;
}

/// <summary>
/// 7-Zip / WinRAR tarzı "Arşive ekle" diyaloğu. Hızlı profil seçilince biçim, yöntem, seviye ve solid ayarlanır;
/// bunlardan biri elle değişirse seçim "özel" olur. Boyut ve süre tahmini arka planda hesaplanır.
/// </summary>
public sealed class CreateArchiveViewModel : ObservableObject
{
    private static readonly (string Label, long? Bytes)[] VolumeChoiceList =
    [
        ("Bölünmesin", null),
        ("100 MB", 100L << 20),
        ("700 MB (CD)", 700L << 20),
        ("4 GB (FAT32)", (4L << 30) - (1L << 20)),
        ("Özel…", -1),
    ];

    private static readonly SizeOption AutomaticSize = new("Otomatik (seviyeye göre)", null);

    private readonly bool _hasSevenZip;
    private readonly bool _hasZpaq;
    private IReadOnlyList<SourceItem> _collected = [];
    private CancellationTokenSource? _scanCts;
    private bool _applyingPreset;
    private bool _refillingLists;

    private int _selectedPresetIndex = 1;
    private int _selectedFormatIndex;
    private int _methodIndex;
    private double _level = 5;
    private bool _solid = true;
    private double _threads = double.NaN;
    private int _dictionaryIndex;
    private double _wordSize = double.NaN;
    private double _memoryLimitGb = double.NaN;
    private int _volumeIndex;
    private double _customVolumeMb = 1024;
    private string _targetName = "";
    private string _targetFolder = "";
    private bool _targetTouched;
    private bool _usePassword;
    private string _password = "";
    private string _confirmPassword = "";
    private bool _encryptHeaders = true;
    private string _customEstimate = "";
    private string _sourcesSummary = "";
    private bool _mostlyCompressed;
    private int _estimateVersion;
    private string _tuningText = "";
    private string _validationMessage = "";
    private string _notice = "";
    private string? _freeName;

    /// <param name="canWrite">Motorların yazabildiği biçim ve yöntemler; null ise yalnızca yönetilen motor.</param>
    public CreateArchiveViewModel(IEnumerable<string> sources, Func<ArchiveFormat, string, bool>? canWrite,
        bool hasSevenZip = true, bool hasZpaq = false)
    {
        _hasSevenZip = canWrite is not null && hasSevenZip;
        _hasZpaq = canWrite is not null && hasZpaq;
        // 7z.dll yoksa yalnızca yönetilen motorun yazabildikleri: zip, tar, tar.gz.
        canWrite ??= static (format, method) => format switch
        {
            ArchiveFormat.Zip => method is "Deflate" or "Copy",
            ArchiveFormat.GZip => method == "Deflate",
            _ => format == ArchiveFormat.Tar,
        };

        FormatOption Option(string label, ArchiveFormat format, bool tarWrapped) =>
            new(label, "." + label, format, tarWrapped, CompressionMethods.For(format, canWrite));
        FormatOption[] formats =
        [
            Option("7z", ArchiveFormat.SevenZip, false),
            Option("zip", ArchiveFormat.Zip, false),
            Option("zpaq", ArchiveFormat.Zpaq, false),
            Option("tar.zst", ArchiveFormat.Zstd, true),
            Option("tar.xz", ArchiveFormat.Xz, true),
            Option("tar.lz4", ArchiveFormat.Lz4, true),
            Option("tar.br", ArchiveFormat.Brotli, true),
            Option("tar.lz5", ArchiveFormat.Lz5, true),
            Option("tar.liz", ArchiveFormat.Lizard, true),
            Option("tar.gz", ArchiveFormat.GZip, true),
            Option("tar.bz2", ArchiveFormat.BZip2, true),
            Option("tar", ArchiveFormat.Tar, false),
            Option("wim", ArchiveFormat.Wim, false),
        ];
        Formats = formats.Where(f => f.Methods.Count > 0).ToArray();

        var hasExtended = canWrite(ArchiveFormat.Zstd, "ZSTD") && canWrite(ArchiveFormat.SevenZip, "ZSTD");
        // Kurulu motorların yazamadığı biçimdekiler (ek motor yokken tar.zst, zpaqfranz yokken zpaq) listelenmez.
        Presets = CompressionPreset.All
            .Where(p => Formats.Any(f => f.Format == p.Format && f.TarWrapped == p.TarWrapped))
            .Select(p => new PresetOption(p,
                effective: _hasSevenZip && p.Format == ArchiveFormat.SevenZip
                    ? CompressionPreset.ForEngines(p.Id, true, hasExtended, _hasZpaq)
                    : p))
            .ToArray();
        FillMethods();
        foreach (var source in sources)
            AddSource(source);
        Sources.CollectionChanged += (_, _) => OnSourcesChanged();

        SelectedPresetIndex = Math.Max(0, Presets.ToList().FindIndex(p => p.Preset == CompressionPreset.Balanced));
        OnSourcesChanged();
    }

    public ObservableCollection<SourceRow> Sources { get; } = [];
    public bool HasSources => Sources.Count > 0;
    public bool HasNoSources => Sources.Count == 0;

    public void AddSource(string path)
    {
        if (!Sources.Any(s => string.Equals(s.FullPath, path, StringComparison.OrdinalIgnoreCase)))
            Sources.Add(new SourceRow(path));
    }

    public IReadOnlyList<PresetOption> Presets { get; }
    public IReadOnlyList<FormatOption> Formats { get; }
    public ObservableCollection<CompressionMethod> Methods { get; } = [];
    public ObservableCollection<SizeOption> Dictionaries { get; } = [];
    /// <summary>Yönetilen motor ciltlere bölemez; 7z.dll veya ZPAQ yoksa yalnızca "Bölünmesin".</summary>
    public IReadOnlyList<string> VolumeChoices => (_hasSevenZip || _hasZpaq) ? [.. VolumeChoiceList.Select(v => v.Label)] : [VolumeChoiceList[0].Label];

    /// <summary>-1: özel ayarlar.</summary>
    public int SelectedPresetIndex
    {
        get => _selectedPresetIndex;
        set
        {
            if (!SetProperty(ref _selectedPresetIndex, value) && value < 0)
                return;
            if (value >= 0)
                ApplyPreset(Presets[value].Effective);
            OnPropertyChanged(nameof(PresetNote));
        }
    }

    /// <summary>"Hızlı profil" altındaki satır: seçeneğin açıklaması ya da özel ayarların tahmini.</summary>
    public string PresetNote => _selectedPresetIndex >= 0 ? Presets[_selectedPresetIndex].Description : _customEstimate;

    /// <summary>Alt çubukta her zaman görünen özet: tahmin + donanım ayarı.</summary>
    public string SummaryBarText
    {
        get
        {
            var est = _selectedPresetIndex >= 0 ? Presets[_selectedPresetIndex].Estimate : _customEstimate;
            if (string.IsNullOrEmpty(est) && string.IsNullOrEmpty(_tuningText))
                return "Dosya veya klasör ekleyin; boyut ve süre tahmini burada görünür.";
            if (string.IsNullOrEmpty(est))
                return _tuningText;
            if (string.IsNullOrEmpty(_tuningText))
                return est;
            return $"{est}  ·  {_tuningText}";
        }
    }

    public int SelectedFormatIndex
    {
        get => _selectedFormatIndex;
        set
        {
            if (value < 0 || !SetProperty(ref _selectedFormatIndex, value))
                return;
            FillMethods();
            SetMethodIndex(0);
            UseMethodDefaults();
            OnPropertyChanged(nameof(Format));
            OnPropertyChanged(nameof(Extension));
            OnPropertyChanged(nameof(CanEncrypt));
            OnPropertyChanged(nameof(CanEncryptHeaders));
            OnPropertyChanged(nameof(AlwaysEncryptsHeaders));
            OnPropertyChanged(nameof(CanSolid));
            OnPropertyChanged(nameof(SolidOn));
            OnPropertyChanged(nameof(HasLevels));
            MarkCustom();
        }
    }

    public FormatOption Format => Formats[Math.Clamp(_selectedFormatIndex, 0, Formats.Count - 1)];
    public CompressionMethod Method => Methods[Math.Clamp(_methodIndex, 0, Methods.Count - 1)];
    public double MinLevel => Method.MinLevel;
    public double MaxLevel => Method.MaxLevel;
    public bool HasDictionary => Method.HasDictionary;
    public bool HasWordSize => Method.WordRange is not null;
    public double MinWordSize => Method.WordRange?.Min ?? 0;
    public double MaxWordSize => Method.WordRange?.Max ?? 0;
    public string DictionaryHeader => Method.Id == "PPMD" ? "Model belleği" : "Sözlük boyutu";
    public string WordSizeHeader => Method.Id == "PPMD" ? "Model derecesi" : "Kelime boyu";
    public bool CanEncrypt => Format.CanEncrypt;
    public bool CanEncryptHeaders => Format.CanEncryptHeaders;
    public bool AlwaysEncryptsHeaders => Format.AlwaysEncryptsHeaders;
    public bool CanSolid => Format.CanSolid;
    public bool HasLevels => Method.MaxLevel > 0;

    public int MethodIndex
    {
        get => _methodIndex;
        set
        {
            if (_refillingLists || value < 0 || !SetProperty(ref _methodIndex, value))
                return;
            UseMethodDefaults();
            MarkCustom();
        }
    }

    public double Level
    {
        get => _level;
        set
        {
            if (SetProperty(ref _level, Math.Round(Math.Clamp(value, MinLevel, MaxLevel))))
            {
                OnPropertyChanged(nameof(LevelHeader));
                MarkCustom();
            }
        }
    }

    public string LevelHeader
    {
        get
        {
            if (!HasLevels)
                return "Sıkıştırma düzeyi (yok)";
            var lvl = (int)_level;
            var tag = Method.Id.ToUpperInvariant() switch
            {
                "ZPAQ" => lvl switch
                {
                    0 => "Depola",
                    1 => "Hızlı (LZ77)",
                    2 => "Dengeli",
                    3 => "Yüksek (BWT)",
                    4 => "Maksimum",
                    _ => "Ultra (PAQ)",
                },
                "ZSTD" => lvl switch
                {
                    <= 3 => "Hızlı",
                    <= 9 => "Normal",
                    <= 15 => "Yüksek",
                    <= 19 => "Maksimum",
                    _ => "Ultra",
                },
                "LIZARD" => lvl switch
                {
                    <= 19 => "Hızlı",
                    <= 29 => "Normal",
                    <= 39 => "Yüksek",
                    _ => "Ultra",
                },
                _ => lvl switch
                {
                    0 when Format.Format is ArchiveFormat.SevenZip or ArchiveFormat.Zip => "Depola",
                    <= 1 => "En hızlı",
                    <= 3 => "Hızlı",
                    <= 5 => "Normal",
                    <= 7 => "Maksimum",
                    _ => "Ultra",
                },
            };
            return $"Sıkıştırma düzeyi: {lvl} — {tag} ({MinLevel:0}–{MaxLevel:0})";
        }
    }

    public bool Solid
    {
        get => _solid;
        set
        {
            if (SetProperty(ref _solid, value))
            {
                OnPropertyChanged(nameof(SolidOn));
                MarkCustom();
            }
        }
    }

    /// <summary>Anahtarın gösterdiği: biçim solid olamıyorsa (zip) kapalı.</summary>
    public bool SolidOn
    {
        get => CanSolid && _solid;
        set
        {
            if (CanSolid)
                Solid = value;
        }
    }

    /// <summary>NaN: otomatik (tüm çekirdekler).</summary>
    public double Threads
    {
        get => _threads;
        set
        {
            if (SetProperty(ref _threads, value))
            {
                UpdateEstimate();
                UpdatePresetEstimates();
            }
        }
    }

    public int DictionaryIndex
    {
        get => _dictionaryIndex;
        set
        {
            if (!_refillingLists && value >= 0 && SetProperty(ref _dictionaryIndex, value))
                MarkCustom();
        }
    }

    /// <summary>NaN: seviyeninki.</summary>
    public double WordSize
    {
        get => _wordSize;
        set
        {
            if (!_refillingLists && !_wordSize.Equals(value) && SetProperty(ref _wordSize, value))
                MarkCustom();
        }
    }

    /// <summary>NaN: boş belleğe göre.</summary>
    public double MemoryLimitGb
    {
        get => _memoryLimitGb;
        set
        {
            if (!_memoryLimitGb.Equals(value) && SetProperty(ref _memoryLimitGb, value))
            {
                UpdateEstimate();
                UpdatePresetEstimates();
            }
        }
    }

    public int VolumeIndex
    {
        get => _volumeIndex;
        set
        {
            if (value >= 0 && SetProperty(ref _volumeIndex, value))
            {
                OnPropertyChanged(nameof(IsCustomVolume));
                Validate();
            }
        }
    }

    public bool IsCustomVolume => VolumeChoiceList[_volumeIndex].Bytes == -1;

    public double CustomVolumeMb
    {
        get => _customVolumeMb;
        set
        {
            if (SetProperty(ref _customVolumeMb, value))
                Validate();
        }
    }

    /// <summary>Arşivin uzantısız adı. Elle değiştirilene kadar kaynaklara göre kendiliğinden belirlenir.</summary>
    public string TargetName
    {
        get => _targetName;
        set
        {
            if (!SetProperty(ref _targetName, value))
                return;
            _targetTouched = true;
            Validate();
        }
    }

    public string TargetFolder
    {
        get => _targetFolder;
        set
        {
            if (!SetProperty(ref _targetFolder, value))
                return;
            _targetTouched = true;
            Validate();
        }
    }

    public string Extension => Format.Extension;

    /// <summary>Ada uzantı da yazıldıysa ("yedek.7z") ikinci kez eklenmez.</summary>
    private string TargetPath
    {
        get
        {
            var name = _targetName.Trim();
            if (!name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
                name += Extension;
            return Path.Combine(_targetFolder.Trim(), name);
        }
    }

    public bool UsePassword
    {
        get => _usePassword;
        set
        {
            if (SetProperty(ref _usePassword, value))
                Validate();
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
                Validate();
        }
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set
        {
            if (SetProperty(ref _confirmPassword, value))
                Validate();
        }
    }

    public bool EncryptHeaders { get => _encryptHeaders; set => SetProperty(ref _encryptHeaders, value); }

    /// <summary>Eklenenlerin toplamı: "48 dosya · 312 MB".</summary>
    public string SourcesSummary { get => _sourcesSummary; private set => SetProperty(ref _sourcesSummary, value); }

    /// <summary>İşin bu bilgisayarda gerçekten kullanacağı kaynaklar: "24 iş parçacığı · 512 MB sözlük · ≈ 3,7 GB bellek".</summary>
    public string TuningText { get => _tuningText; private set => SetProperty(ref _tuningText, value); }

    public string ValidationMessage
    {
        get => _validationMessage;
        private set
        {
            if (SetProperty(ref _validationMessage, value))
            {
                OnPropertyChanged(nameof(HasValidationMessage));
                OnPropertyChanged(nameof(IsValid));
            }
        }
    }

    public bool HasValidationMessage => _validationMessage.Length > 0;

    /// <summary>Hedefte aynı adda arşiv var; "Oluştur" onun yerine yenisini yazar.</summary>
    public bool WillOverwrite => _freeName is not null;
    public string OverwriteText => WillOverwrite ? $"{Path.GetFileName(TargetPath)} zaten var, yerine yenisi yazılacak." : "";
    public string FreeNameText => $"\"{_freeName}\" adını kullan";

    public void UseFreeName()
    {
        if (_freeName is not null)
            TargetName = _freeName;
    }

    /// <summary>Engellemeyen uyarı: seçilen biçim parolayı kullanmaz, dosyalar zaten sıkıştırılmış…</summary>
    public string Notice
    {
        get => _notice;
        private set
        {
            if (SetProperty(ref _notice, value))
                OnPropertyChanged(nameof(HasNotice));
        }
    }

    public bool HasNotice => _notice.Length > 0;
    public bool IsValid => _validationMessage.Length == 0 && Sources.Count > 0;

    /// <summary>Seçili ayarlarla preset (özel ise elle girilenler).</summary>
    public CompressionPreset BuildPreset()
    {
        var format = Format;
        var method = Method;
        var basePreset = _selectedPresetIndex >= 0 ? Presets[_selectedPresetIndex].Effective : CompressionPreset.Balanced;
        return basePreset with
        {
            Id = _selectedPresetIndex >= 0 ? basePreset.Id : "custom",
            Format = format.Format,
            TarWrapped = format.TarWrapped,
            Method = method.Id,
            Level = HasLevels ? (int)_level : 0,
            Solid = format.CanSolid && _solid,
            Dictionary = HasDictionary && _dictionaryIndex < Dictionaries.Count ? Dictionaries[_dictionaryIndex].Bytes : null,
            WordSize = HasWordSize && !double.IsNaN(_wordSize) ? (int)Math.Clamp(_wordSize, MinWordSize, MaxWordSize) : null,
        };
    }

    public CreateRequest BuildRequest()
    {
        var volume = VolumeChoiceList[_volumeIndex].Bytes switch
        {
            -1 => (long)(_customVolumeMb * (1 << 20)),
            var bytes => bytes,
        };
        var password = CanEncrypt && _usePassword && _password.Length > 0 ? _password : null;
        return new CreateRequest(
            Path.GetFullPath(TargetPath),
            [.. Sources.Select(s => s.FullPath)],
            BuildPreset(),
            password,
            EncryptHeaders: password is not null && CanEncryptHeaders && _encryptHeaders,
            VolumeSize: volume,
            Threads: ThreadCount,
            MemoryLimit: MemoryLimitBytes);
    }

    private int? ThreadCount => double.IsNaN(_threads) ? null : (int)Math.Clamp(_threads, 1, 128);
    private long? MemoryLimitBytes => double.IsNaN(_memoryLimitGb) ? null : (long)(Math.Clamp(_memoryLimitGb, 0.25, 1024) * (1L << 30));

    // --- İç işler -----------------------------------------------------------------------------------

    private void ApplyPreset(CompressionPreset preset)
    {
        _applyingPreset = true;
        try
        {
            var index = Formats.ToList().FindIndex(f => f.Format == preset.Format && f.TarWrapped == preset.TarWrapped);
            if (index >= 0)
                SelectedFormatIndex = index;
            SetMethodIndex(Math.Max(0, Methods.ToList().FindIndex(m => m.Id.Equals(preset.Method, StringComparison.OrdinalIgnoreCase))));
            UseMethodDefaults();
            Level = preset.Level;
            SelectDictionary(preset.Dictionary);
            WordSize = preset.WordSize ?? double.NaN;
            Solid = preset.Solid;
        }
        finally
        {
            _applyingPreset = false;
        }
        UpdateEstimate();
        Validate();
    }

    /// <summary>Liste yeniden doldurulunca ComboBox seçimi düşer; değer aynı olsa da bildirilir.</summary>
    private void SetMethodIndex(int index)
    {
        _methodIndex = index;
        OnPropertyChanged(nameof(MethodIndex));
    }

    private void FillMethods()
    {
        _refillingLists = true;
        Methods.Clear();
        foreach (var method in Format.Methods)
            Methods.Add(method);
        _refillingLists = false;
    }

    /// <summary>Yöntem değişince seviye, sözlük ve kelime boyu onun aralığına ve varsayılanına geçer.</summary>
    private void UseMethodDefaults()
    {
        var method = Method;
        _refillingLists = true;
        Dictionaries.Clear();
        Dictionaries.Add(AutomaticSize);
        // En büyük değer ikinin üssü değilse (LZMA: 3840 MB) listeye ayrıca girer.
        var maximum = CompressionTuner.MaxDictionary(method.Id);
        for (var size = 1L << 20; size <= maximum; size *= 2)
            Dictionaries.Add(new(ByteSize.Format(size), size));
        if (maximum > 0 && Dictionaries[^1].Bytes != maximum)
            Dictionaries.Add(new($"{maximum >> 20:N0} MB", maximum));
        _refillingLists = false;

        _dictionaryIndex = 0;
        _wordSize = double.NaN;
        foreach (var name in new[]
                 {
                     nameof(Method), nameof(MinLevel), nameof(MaxLevel), nameof(HasLevels), nameof(HasDictionary), nameof(DictionaryIndex),
                     nameof(DictionaryHeader), nameof(HasWordSize), nameof(MinWordSize), nameof(MaxWordSize), nameof(WordSize), nameof(WordSizeHeader),
                 })
            OnPropertyChanged(name);
        _level = method.DefaultLevel;
        OnPropertyChanged(nameof(Level));
        OnPropertyChanged(nameof(LevelHeader));
    }

    private void SelectDictionary(long? bytes)
    {
        _dictionaryIndex = Math.Max(0, Dictionaries.ToList().FindIndex(d => d.Bytes == bytes));
        OnPropertyChanged(nameof(DictionaryIndex));
    }

    private void MarkCustom()
    {
        if (!_applyingPreset && _selectedPresetIndex >= 0)
        {
            _selectedPresetIndex = -1;
            OnPropertyChanged(nameof(SelectedPresetIndex));
            OnPropertyChanged(nameof(PresetNote));
        }
        if (!_applyingPreset)
        {
            UpdateEstimate();
            Validate();
        }
    }

    private async void OnSourcesChanged()
    {
        _scanCts?.Cancel();
        var cts = _scanCts = new CancellationTokenSource();
        OnPropertyChanged(nameof(HasSources));
        OnPropertyChanged(nameof(HasNoSources));
        var sources = Sources.Select(s => s.FullPath).ToList();
        if (!_targetTouched)
            FollowSources(sources);
        Validate();
        if (sources.Count == 0)
        {
            _collected = [];
            _mostlyCompressed = false;
            SourcesSummary = "";
            SetCustomEstimate("");
            TuningText = "";
            UpdatePresetEstimates();
            return;
        }

        SourcesSummary = "Dosyalar sayılıyor…";
        try
        {
            var collected = await Task.Run(() => SourceCollector.Collect(sources), cts.Token);
            if (cts.IsCancellationRequested)
                return;
            _collected = collected;
            UpdateEstimate();
            UpdatePresetEstimates();
            Validate();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!cts.IsCancellationRequested)
                SourcesSummary = $"Okunamadı: {ex.Message}";
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void UpdateEstimate()
    {
        if (_collected.Count == 0)
            return;
        var estimate = CompressionEstimator.Estimate(_collected, BuildPreset(), ThreadCount, MemoryLimitBytes);
        SourcesSummary = $"{estimate.Files:N0} dosya · {ByteSize.Format(estimate.InputBytes)}";
        SetCustomEstimate($"Tahmin: {Describe(estimate)}");
        _mostlyCompressed = estimate.AlreadyCompressedBytes > estimate.InputBytes / 2;

        var tuning = estimate.Tuning;
        var threads = tuning.Threads * (tuning.ThreadsPerFile ?? 1);
        TuningText = $"{threads} iş parçacığı" +
                     (tuning.Dictionary is { } dictionary ? $" · {ByteSize.Format(dictionary)} {(Method.Id == "PPMD" ? "model" : "sözlük")}" : "") +
                     $" · en çok ≈ {ByteSize.Format(tuning.EstimatedMemory)} bellek" +
                     (tuning.DecoderMemory >= 256L << 20 ? $" · açacak bilgisayarda {ByteSize.Format(tuning.DecoderMemory)} boş bellek gerekir" : "");
        OnPropertyChanged(nameof(SummaryBarText));
    }

    private void SetCustomEstimate(string text)
    {
        _customEstimate = text;
        OnPropertyChanged(nameof(PresetNote));
        OnPropertyChanged(nameof(SummaryBarText));
    }

    /// <summary>"≈ 122 MB · 12 sn"</summary>
    private static string Describe(CompressionEstimate estimate)
    {
        var time = estimate.EstimatedTime.TotalSeconds switch
        {
            < 2 => "birkaç sn",
            < 90 => $"{estimate.EstimatedTime.TotalSeconds:0} sn",
            < 5400 => $"{estimate.EstimatedTime.TotalMinutes:0} dk",
            _ => $"{estimate.EstimatedTime.TotalHours:0.#} saat",
        };
        return $"≈ {Rough(estimate.EstimatedBytes)} · {time}";
    }

    /// <summary>Tahmin olduğu belli olsun: 10 birimden büyükse ondalık gösterilmez ("165 MB").</summary>
    private static string Rough(long bytes)
    {
        var unit = 1L;
        while (bytes / unit >= 1024)
            unit *= 1024;
        return bytes / unit >= 10 ? ByteSize.Format(bytes / unit * unit).Replace(",0 ", " ").Replace(".0 ", " ") : ByteSize.Format(bytes);
    }

    /// <summary>Her seçeneğin kendi tahmini. On binlerce dosyada bile diyalog takılmasın diye arka planda hesaplanır.</summary>
    private async void UpdatePresetEstimates()
    {
        var version = ++_estimateVersion;
        var (files, threads, memory) = (_collected, ThreadCount, MemoryLimitBytes);
        var texts = files.Count == 0
            ? []
            : await Task.Run(() => Presets
                .Select(p => Describe(CompressionEstimator.Estimate(files, p.Effective, threads, memory)))
                .ToArray());
        if (version != _estimateVersion)
            return;
        for (var i = 0; i < Presets.Count; i++)
            Presets[i].Estimate = texts.Length > i ? texts[i] : "";
        OnPropertyChanged(nameof(SummaryBarText));
    }

    /// <summary>Ad ve konum kaynakları izler: "Belgeler" klasörü → yanında "Belgeler".</summary>
    private void FollowSources(IReadOnlyList<string> sources)
    {
        var target = ArchiveNaming.DefaultTarget(sources, "");
        SetProperty(ref _targetName, Path.GetFileName(target), nameof(TargetName));
        SetProperty(ref _targetFolder, Path.GetDirectoryName(target) ?? "", nameof(TargetFolder));
    }

    /// <summary>Hiç kaynak yokken uyarı gösterilmez: boş liste zaten ne yapılacağını söyler, "Oluştur" kapalıdır.</summary>
    private void Validate()
    {
        ValidationMessage = Sources.Count == 0 ? ""
            : string.IsNullOrWhiteSpace(_targetName) ? "Arşive bir ad verin."
            : _targetName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "Adda şu karakterler olamaz: \\ / : * ? \" < > |"
            : !Path.IsPathFullyQualified(_targetFolder.Trim()) ? "Arşivin kaydedileceği klasörü seçin (ör. C:\\Yedek)."
            : Sources.Any(s => string.Equals(Path.GetFullPath(s.FullPath), Path.GetFullPath(TargetPath), StringComparison.OrdinalIgnoreCase))
                ? "Arşiv, sıkıştırılan dosyalardan birinin üzerine yazılamaz. Adı ya da konumu değiştirin."
            : _usePassword && CanEncrypt && _password.Length == 0 ? "Parolayı yazın ya da parola korumasını kapatın."
            : _usePassword && CanEncrypt && ArchivePasswordRules.Problem(Format.Format, _password) is { } problem ? problem
            : _usePassword && CanEncrypt && _password != _confirmPassword ? "Parolalar aynı değil."
            : IsCustomVolume && _customVolumeMb is not (>= 1) ? "Parça boyutu en az 1 MB olmalı."
            : "";
        OnPropertyChanged(nameof(IsValid));

        _freeName = TargetExists() ? Path.GetFileName(ArchiveNaming.Unique(TargetPath))[..^Extension.Length] : null;
        OnPropertyChanged(nameof(WillOverwrite));
        OnPropertyChanged(nameof(OverwriteText));
        OnPropertyChanged(nameof(FreeNameText));

        var notices = new[]
        {
            _usePassword && !CanEncrypt ? $"{Format.Label} parola koyamaz; arşiv parolasız oluşturulacak. Parola için 7z, zip veya zpaq seçin." : null,
            _mostlyCompressed ? "Dosyaların çoğu zaten sıkıştırılmış (video, resim, arşiv); hangi ayarla olursa olsun pek küçülmez." : null,
            CompressionMethods.CompatibilityNote(Format.Format, Method.Id),
        };
        Notice = string.Join("\n", notices.Where(n => n is not null));
    }

    private bool TargetExists()
    {
        try
        {
            if (Sources.Count == 0 || string.IsNullOrWhiteSpace(_targetName) || !Path.IsPathFullyQualified(_targetFolder.Trim()))
                return false;
            return File.Exists(TargetPath) || File.Exists(TargetPath + ".001");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
