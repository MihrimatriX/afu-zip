using AfuZip.Core;

namespace AfuZip.Engine.SevenZip;

/// <summary>
/// 7-Zip tabanlı ana motor: ~50 biçimi okur; 7z, zip, tar, gzip, bzip2, xz, zstd, wim yazar ve günceller. İki DLL kullanır,
/// ikisi de paketle gelir:
/// <list type="bullet">
/// <item><b>Resmî 7-Zip</b> (7z.dll): arşivleri bu açar, çünkü güvenlik düzeltmeleri önce buraya gelir.</item>
/// <item><b>7-Zip ZS</b> (7z-zs.dll): yalnızca resmî sürümde olmayan işler: Zstandard, Brotli, LZ4, LZ5, Lizard ve Fast
/// LZMA2 ile sıkıştırma, tar.zst oluşturma ve bu yöntemlerle yapılmış arşivleri açma.</item>
/// </list>
/// Resmî motorun tanıyıp da bozuk bulduğu dosya ikinciye denettirilmez: daha eski kod tabanındaki bir açık böyle tetiklenemez.
/// </summary>
public sealed class SevenZipEngine : IArchiveEngine
{
    private readonly Lazy<SevenZipLibrary?> _library;
    private readonly Lazy<SevenZipLibrary?> _extended;

    public SevenZipEngine(string? libraryPath = null)
    {
        _library = new(() => SevenZipLibrary.TryLoad(libraryPath));
        _extended = new(() => _library.Value is { } primary
            ? SevenZipLibrary.TryLoad(SevenZipLibrary.ExtendedCandidatePaths(primary.Path))
            : null);
    }

    public string Name => "7-zip";

    public bool IsAvailable => _library.Value is not null;

    /// <summary>Yüklenen 7z.dll'in yolu; bulunamadıysa null.</summary>
    public string? LibraryPath => _library.Value?.Path;

    /// <summary>Ek yöntemlerin motoru (7-Zip ZS); bulunamadıysa null.</summary>
    public string? ExtendedLibraryPath => _extended.Value?.Path;

    /// <summary>İki motorun birlikte tanıdığı biçimler; ikisinde de varsa yazabilen gösterilir.</summary>
    public IReadOnlyList<SevenZipFormat> Formats
    {
        get
        {
            var formats = (_library.Value?.Formats ?? []).ToList();
            foreach (var extra in _extended.Value?.Formats ?? [])
            {
                var index = formats.FindIndex(f => f.Name.Equals(extra.Name, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                    formats.Add(extra);
                else if (extra.CanUpdate && !formats[index].CanUpdate)
                    formats[index] = extra;
            }
            return formats;
        }
    }

    /// <summary>Zstandard ile sıkıştırılabiliyor mu: 7-Zip ZS motoru gerekir (resmî 7-Zip zstd'yi yalnızca açar).</summary>
    public bool HasZstd => CanWrite(ArchiveFormat.SevenZip, "ZSTD") && CanWrite(ArchiveFormat.Zstd, "ZSTD");

    /// <summary>Motorların sıkıştırabildiği yöntemler (LZMA2, PPMD, ZSTD, BROTLI...).</summary>
    internal IReadOnlySet<string> EncoderMethods =>
        new HashSet<string>([.. _library.Value?.EncoderMethods ?? NoMethods, .. _extended.Value?.EncoderMethods ?? NoMethods],
            StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlySet<string> NoMethods = new HashSet<string>();

    /// <summary>Verilen biçim bu yöntemle yazılabiliyor mu (yedek yönteme düşmeden).</summary>
    public bool CanWrite(ArchiveFormat format, string method) =>
        SevenZipLibrary.HandlerName(format) is { } handler &&
        (_library.Value?.CanEncode(handler, method) == true || _extended.Value?.CanEncode(handler, method) == true);

    // 7-Zip bilinmeyen formatları da imza ve uzantıyla dener; bu yüzden Unknown dahil her formatı okur.
    public bool Supports(ArchiveFormat format, Capability needed)
    {
        if (_library.Value is null)
            return false;
        if (needed == Capability.Read)
            return true;
        if (SevenZipLibrary.HandlerName(format) is not { } handler ||
            _library.Value.FindFormat(handler) is not { CanUpdate: true } && _extended.Value?.FindFormat(handler) is not { CanUpdate: true })
            return false;
        return !needed.HasFlag(Capability.Encrypt) || format is ArchiveFormat.SevenZip or ArchiveFormat.Zip;
    }

    public Task<IArchiveReader> OpenAsync(string archivePath, OpenOptions options, CancellationToken ct = default)
    {
        var library = RequireLibrary();
        return Task.Run<IArchiveReader>(() => OpenReader(library, archivePath, options, ct), ct);
    }

    public Task CreateAsync(CreateRequest request, IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default)
    {
        RequireLibrary();
        return Task.Run(() => SevenZipWriter.Create(LibraryFor, request, progress, ct), ct);
    }

    public Task<PendingArchive> PrepareUpdateAsync(string archivePath, ArchiveUpdate update, OpenOptions options,
        IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default)
    {
        var library = RequireLibrary();
        return Task.Run(() =>
        {
            // Komut satırından verilen parola, parola sağlayıcısının (diyalog) önüne geçer.
            if (update.Password is { } given)
                options = options with { Passwords = new StaticPasswordProvider(given) };

            var reader = OpenReader(library, archivePath, options, ct);
            // Güncelleme arşivi açan nesneyle yapılır: eklenecek dosyaların yöntemini o motor yazamıyorsa öbürüyle açılır.
            if (update.Preset is { } preset && !preset.Stores && !reader.Library.CanEncode(reader.FormatName, preset.Method) &&
                _extended.Value is { } extended && extended.CanEncode(reader.FormatName, preset.Method))
                reader = Reopen(reader, extended, archivePath, options, ct);
            return new PendingArchive(SevenZipWriter.PrepareUpdate(reader, archivePath, update, progress, ct));
        }, ct);
    }

    private SevenZipLibrary RequireLibrary() => _library.Value ?? throw new NotSupportedException("7z.dll bulunamadı.");

    /// <summary>İstenen biçim ve yöntemi yazabilen motor; ikisi de yazamıyorsa resmî olan (yazıcı yedek yönteme düşer).</summary>
    private SevenZipLibrary LibraryFor(string handler, string method)
    {
        var primary = RequireLibrary();
        return !primary.CanEncode(handler, method) && _extended.Value is { } extended && extended.CanEncode(handler, method)
            ? extended
            : primary;
    }

    private SevenZipReader OpenReader(SevenZipLibrary primary, string path, OpenOptions options, CancellationToken ct)
    {
        // Resmî motorun hiç tanımadığı biçimler (.lz4, .br, .lz5, .liz) doğrudan ikinciye gider.
        if (_extended.Value is { } extra && SevenZipReader.CandidatesFor(primary, path, options).Count == 0)
            return SevenZipReader.Open(extra, path, options, ct, format => primary.FindFormat(format.Name) is null);

        var reader = SevenZipReader.Open(primary, path, options, ct);
        // 7z açıldı ama içindeki bir yöntem resmî motorda yok (LZ4, Brotli...): aynı arşivi ek motor çözer.
        if (_extended.Value is { } extended && reader.Format == ArchiveFormat.SevenZip && reader.Entries.Any(e => HasUnknownMethod(e.Method)))
            return Reopen(reader, extended, path, options, ct);
        return reader;
    }

    private static SevenZipReader Reopen(SevenZipReader reader, SevenZipLibrary library, string path, OpenOptions options, CancellationToken ct)
    {
        // Başlığı şifreli arşivde parola ikinci kez sorulmasın.
        if (reader.HeadersEncrypted && reader.KnownPassword is { } password)
            options = options with { Passwords = new KnownPasswordProvider(password, options.Passwords) };
        var name = reader.FormatName;
        reader.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return SevenZipReader.Open(library, path, options, ct, format => format.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>7-Zip tanımadığı yöntemi adıyla değil kimliğiyle, onaltılık yazar: "4F71104" (LZ4), "BCJ 4F71102".</summary>
    internal static bool HasUnknownMethod(string? method) =>
        method is not null && method.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split(':')[0])
            .Any(name => name.Length >= 5 && name.All(char.IsAsciiHexDigitUpper));

    /// <summary>Önce bilinen parolayı verir; reddedilirse asıl sağlayıcıya (diyalog) döner.</summary>
    private sealed class KnownPasswordProvider(string password, IPasswordProvider? inner) : IPasswordProvider
    {
        private string? _known = password;

        public ValueTask<string?> GetPasswordAsync(string archivePath, CancellationToken ct = default) =>
            _known is { } known ? ValueTask.FromResult<string?>(known)
            : inner?.GetPasswordAsync(archivePath, ct) ?? ValueTask.FromResult<string?>(null);

        public void OnPasswordRejected(string archivePath)
        {
            _known = null;
            inner?.OnPasswordRejected(archivePath);
        }
    }
}
