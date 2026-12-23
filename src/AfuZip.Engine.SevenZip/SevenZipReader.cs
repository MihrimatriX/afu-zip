using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices.Marshalling;
using AfuZip.Core;
using AfuZip.Engine.SevenZip.Interop;

namespace AfuZip.Engine.SevenZip;

/// <summary>
/// 7z.dll ile açılmış bir arşiv. IInArchive thread-safe olmadığı için tüm erişimler tek bir kapıdan geçer.
/// </summary>
internal sealed class SevenZipReader : IArchiveReader
{
    private readonly IInArchive _archive;
    private readonly FileStream _file;
    private readonly IReadOnlyList<FileStream> _volumes;
    private readonly IPasswordProvider? _passwords;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Guid _classId;
    private readonly ReadFault _readFault;
    private string? _password;

    /// <summary>SFX gibi önünde veri olan arşivler için tarama sınırı.</summary>
    private const ulong MaxCheckStart = 1 << 20;

    private const int MaxExtractThreads = 32;

    private SevenZipReader(SevenZipLibrary library, string path, SevenZipFormat format, IInArchive archive, FileStream file,
        IReadOnlyList<FileStream> volumes, IReadOnlyList<string> missingVolumes, IPasswordProvider? passwords, string? password,
        bool headersEncrypted, ReadFault readFault)
    {
        _readFault = readFault;
        Library = library;
        HeadersEncrypted = headersEncrypted;
        _volumes = volumes;
        ArchivePath = path;
        _classId = format.ClassId;
        FormatName = format.Name;
        Format = FormatFromHandler(format.Name);
        _archive = archive;
        _file = file;
        _passwords = passwords;
        _password = password;
        Entries = ReadEntries();
        IsSolid = ReadArchiveProperty(ItemPropId.Solid, static v => v.AsBool()) ?? false;
        Warnings = ReadWarnings(missingVolumes);
        // 7-Zip okunamayan yeri atlayıp arşivi yine de açtı.
        if (readFault.Take() is { } unread)
            Warnings = [.. Warnings, $"Liste eksik olabilir: {unread.Message}"];
    }

    public string ArchivePath { get; }
    public ArchiveFormat Format { get; }
    public string FormatName { get; }
    public string EngineName => "7-zip";
    public IReadOnlyList<ArchiveEntry> Entries { get; }
    public bool IsSolid { get; }
    public IReadOnlyList<string> Warnings { get; }
    public bool SupportsBatchRead => true;

    /// <summary>Arşiv açılırken parola istendi: 7z'de dosya adları da şifreli (başlık şifreleme).</summary>
    internal bool HeadersEncrypted { get; }

    /// <summary>Güncelleme (IOutArchive) aynı nesne üzerinden yapılır; yalnızca yazıcı kullanır.</summary>
    internal IInArchive InArchive => _archive;

    /// <summary>Son çağrıdan beri arşiv dosyasını okurken çıkan ilk hata; alınınca silinir.</summary>
    internal Exception? TakeReadFault() => _readFault.Take();

    internal string? KnownPassword => _password;

    /// <summary>Arşiv birden çok dosyadan (cilt) okunuyor.</summary>
    internal bool IsMultiVolume => _volumes.Count > 0;

    /// <summary>Arşivi açan motor; güncelleme aynı motorla yapılır.</summary>
    internal SevenZipLibrary Library { get; }

    internal static IReadOnlyList<SevenZipFormat> CandidatesFor(SevenZipLibrary library, string path, OpenOptions options)
    {
        var header = new byte[64 * 1024];
        int headerLength;
        using (var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0))
            headerLength = probe.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return library.CandidatesFor(path, options.FormatHint, header.AsSpan(0, headerLength));
    }

    /// <param name="allow">Denenecek işleyicileri sınırlar (ek motor yalnızca resmî motorda olmayan işler için kullanılır).</param>
    public static unsafe SevenZipReader Open(SevenZipLibrary library, string path, OpenOptions options, CancellationToken ct,
        Func<SevenZipFormat, bool>? allow = null)
    {
        var candidates = CandidatesFor(library, path, options);
        if (allow is not null)
            candidates = [.. candidates.Where(allow)];
        if (candidates.Count == 0)
            throw new InvalidDataException($"7-Zip '{Path.GetFileName(path)}' için uygun bir format işleyicisi bulamadı.");

        foreach (var format in candidates)
        {
            ct.ThrowIfCancellationRequested();

            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
            IInArchive? archive = null;
            var readFault = new ReadFault();
            var callback = new OpenCallback(path, options.Passwords, readFault, ct);
            try
            {
                archive = library.CreateInArchive(format.ClassId);
                var maxCheckStart = MaxCheckStart;
                var hr = archive.Open(Input(path, file, readFault), &maxCheckStart, callback);

                if (hr == HResult.S_OK)
                    return new SevenZipReader(library, path, format, archive, file, [.. callback.Volumes], [.. callback.MissingVolumes],
                        options.Passwords, callback.PasswordUsed, headersEncrypted: callback.PasswordRequested, readFault);

                ct.ThrowIfCancellationRequested();
                if ((readFault.Take() ?? callback.Fault) is { } fault)
                    ExceptionDispatchInfo.Throw(fault);
                if (callback.PasswordRequested)
                {
                    if (callback.PasswordUsed is not null)
                        options.Passwords?.OnPasswordRejected(path);
                    throw new ArchivePasswordException(path, wasProvided: callback.PasswordUsed is not null);
                }
            }
            catch
            {
                Release(archive);
                callback.DisposeVolumes();
                file.Dispose();
                throw;
            }

            archive.Close();
            Release(archive);
            callback.DisposeVolumes();
            file.Dispose();
        }

        throw new InvalidDataException(
            $"7-Zip '{Path.GetFileName(path)}' dosyasını açamadı (denenen: {string.Join(", ", candidates.Select(c => c.Name))}).");
    }

    public async Task<Stream> OpenEntryAsync(int index, CancellationToken ct = default)
    {
        var entry = Entries[index];
        if (entry.IsDirectory)
            throw new InvalidOperationException($"'{entry.Path}' bir klasör.");

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var sink = new SingleEntrySink(entry);
                RunExtract([(uint)index], testMode: 0, sink, _passwords, progress: null, ct);
                return sink.TakeStream(ArchivePath);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Tek Extract çağrısı: solid blok bir kez çözülür, istenen her girdi alıcıya yazılır.</summary>
    public async Task ReadEntriesAsync(IReadOnlyCollection<int> indices, IEntryReceiver receiver,
        IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default)
    {
        ValidateIndices(indices);
        var sorted = indices.Distinct().Order().Select(i => (uint)i).ToArray();
        if (sorted.Length == 0)
            return;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await Task.Run(() => RunExtract(sorted, testMode: 0, new ReceiverSink(receiver, Entries), _passwords, progress, ct), ct)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ExtractionResult> ExtractAsync(IReadOnlyCollection<int>? indices, ExtractionOptions options,
        IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                ValidateIndices(indices);

                var session = new ExtractionSession(ArchivePath, options);
                var sorted = indices?.Distinct().Order().Select(i => (uint)i).ToArray();
                if (PlanFor(sorted, options.DestinationDirectory) is { } plan)
                    RunParallel(plan, testMode: 0, () => new FileSystemSink(session, Entries), progress, ct);
                else
                    RunExtract(sorted, testMode: 0, new FileSystemSink(session, Entries), options.Passwords ?? _passwords, progress, ct);
                return session.Result;
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TestResult> TestAsync(IReadOnlyCollection<int>? indices = null, IProgress<ArchiveProgress>? progress = null,
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                ValidateIndices(indices);
                var result = new TestResult();
                var sorted = indices?.Distinct().Order().Select(i => (uint)i).ToArray();
                if (PlanFor(sorted, destination: null) is { } plan)
                    RunParallel(plan, testMode: 1, () => new TestSink(result, Entries), progress, ct);
                else
                    RunExtract(sorted, testMode: 1, new TestSink(result, Entries), _passwords, progress, ct);
                return result;
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>İş bölünebiliyorsa planı; bölünmesi yarar sağlamıyor ya da sonucu değiştirebiliyorsa null.</summary>
    /// <param name="destination">Çıkarılacak klasör; test için null.</param>
    private ExtractionPlan? PlanFor(uint[]? indices, string? destination)
    {
        // Hasarlı arşivde 7-Zip'in sıralı kurtarma davranışı korunur.
        if (IsMultiVolume || Warnings.Count > 0)
            return null;
        var system = SystemResources.Current();
        var plan = ExtractionPlan.Create(Format, Entries, indices, Math.Min(system.Threads, MaxExtractThreads), system.CompressionBudget);
        if (plan is null || !StorageProfile.IsFastRandomAccess(ArchivePath))
            return null;
        return destination is null ||
               StorageProfile.IsFastRandomAccess(destination) && !ExtractionPlan.HasNameConflicts(Entries, indices, destination)
            ? plan
            : null;
    }

    // 7z.dll indeksleri sınır kontrolü yapmadan kullanır; geçersiz indeks native bellek okuması demektir.
    private void ValidateIndices(IReadOnlyCollection<int>? indices)
    {
        if (indices is not null && indices.Any(i => i < 0 || i >= Entries.Count))
            throw new ArgumentOutOfRangeException(nameof(indices), "Arşivde olmayan bir girdi indeksi istendi.");
    }

    /// <param name="testMode">0 = çıkar, 1 = test (veri açılır, CRC doğrulanır, yazılmaz).</param>
    private void RunExtract(uint[]? indices, int testMode, IExtractSink sink, IPasswordProvider? passwords,
        IProgress<ArchiveProgress>? progress, CancellationToken ct) =>
        RunExtract(_archive, _readFault, indices, testMode, sink, passwords, progress, ct);

    private unsafe void RunExtract(IInArchive archive, ReadFault readFault, uint[]? indices, int testMode, IExtractSink sink, IPasswordProvider? passwords,
        IProgress<ArchiveProgress>? progress, CancellationToken ct)
    {
        bool[]? requested = null;
        if (indices is not null)
        {
            requested = new bool[Entries.Count];
            foreach (var i in indices)
                requested[i] = true;
        }

        readFault.Take(); // önceki işlemden kalan
        var callback = new ExtractCallback(sink, ArchivePath, Entries, requested, passwords, _password, progress, ct);
        int hr;
        if (indices is null)
        {
            hr = archive.Extract(null, uint.MaxValue, testMode, callback);
        }
        else
        {
            fixed (uint* p = indices)
                hr = archive.Extract(p, (uint)indices.Length, testMode, callback);
        }
        callback.Cleanup();

        if (callback.Fault is { } fault)
            ExceptionDispatchInfo.Throw(fault);
        ct.ThrowIfCancellationRequested();
        if (hr != HResult.S_OK && readFault.Take() is { } unread)
            ExceptionDispatchInfo.Throw(unread);
        if (callback.PasswordRequested && callback.PasswordUsed is null)
            throw new ArchivePasswordException(ArchivePath, wasProvided: false);
        if (hr != HResult.S_OK)
            throw new IOException($"7-Zip arşivi çıkaramadı: {HResult.Describe(hr)}.") { HResult = hr };

        // Yanlış parolada Extract yine S_OK döner; hata girdi bazında gelir. Parolayı yalnızca
        // hiçbir girdi parola hatası vermediyse hatırlıyoruz, aksi halde bir sonraki işlemde tekrar sorulur.
        if (callback.PasswordFailed)
        {
            _password = null;
            passwords?.OnPasswordRejected(ArchivePath);
        }
        else if (callback.PasswordUsed is not null)
            _password = callback.PasswordUsed;
    }

    /// <summary>
    /// Bağımsız parçaları yan yana işler: her iş parçacığı arşivi kendi nesnesi ve dosya tanıtıcısıyla açar (IInArchive
    /// thread-safe değildir), sıradaki parçayı alır. Biri hata verirse öbürleri durdurulur ve ilk hata iletilir.
    /// </summary>
    private void RunParallel(ExtractionPlan plan, int testMode, Func<IExtractSink> createSink, IProgress<ArchiveProgress>? progress,
        CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var total = new ProgressSum(progress, plan.TotalBytes, plan.Chunks.Sum(chunk => chunk.Count(i => !Entries[(int)i].IsDirectory)));
        ExceptionDispatchInfo? fault = null;
        var next = -1;

        void Work()
        {
            IInArchive? archive = null;
            FileStream? file = null;
            var readFault = new ReadFault();
            try
            {
                (archive, file) = OpenAgain(readFault, stop.Token);
                var sink = createSink();
                for (int i; (i = Interlocked.Increment(ref next)) < plan.Chunks.Count;)
                {
                    var part = total.Begin();
                    RunExtract(archive, readFault, plan.Chunks[i], testMode, sink, passwords: null, part, stop.Token);
                }
            }
            catch (Exception ex)
            {
                // Öbürlerinin durdurulmasından doğan iptal, asıl nedenin yerine geçmesin.
                Interlocked.CompareExchange(ref fault, ExceptionDispatchInfo.Capture(ex), null);
                stop.Cancel();
            }
            finally
            {
                archive?.Close();
                Release(archive);
                file?.Dispose();
            }
        }

        var threads = new Thread[plan.Workers];
        for (var i = 0; i < threads.Length; i++)
        {
            threads[i] = new Thread(Work) { IsBackground = true, Name = $"AfuZip çıkarma {i + 1}" };
            threads[i].Start();
        }
        foreach (var thread in threads)
            thread.Join();

        ct.ThrowIfCancellationRequested();
        fault?.Throw();
    }

    /// <summary>Arşivi 7-Zip'e okutan akış; okuma hatası dosyanın adıyla <paramref name="readFault"/>'ta kalır.</summary>
    private static InStreamAdapter Input(string path, FileStream file, ReadFault readFault) =>
        new(file, ex => readFault.Set(ReadFault.Describe(path, ex)));

    private unsafe (IInArchive, FileStream) OpenAgain(ReadFault readFault, CancellationToken ct)
    {
        var file = new FileStream(ArchivePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        IInArchive? archive = null;
        try
        {
            archive = Library.CreateInArchive(_classId);
            ulong maxCheckStart = MaxCheckStart;
            var hr = archive.Open(Input(ArchivePath, file, readFault), &maxCheckStart, new OpenCallback(ArchivePath, null, readFault, ct));
            if (hr != HResult.S_OK)
            {
                if (readFault.Take() is { } unread)
                    ExceptionDispatchInfo.Throw(unread);
                throw new IOException($"7-Zip arşivi yeniden açamadı: {HResult.Describe(hr)}.") { HResult = hr };
            }
            archive.GetNumberOfItems(out var count);
            // Dosya bu arada değiştiyse indeksler başka girdileri gösterir.
            if (count != Entries.Count)
                throw new IOException($"'{Path.GetFileName(ArchivePath)}' açıldıktan sonra değişti.");
            return (archive, file);
        }
        catch
        {
            Release(archive);
            file.Dispose();
            throw;
        }
    }

    /// <summary>Parçaların ilerlemesini tek bir toplamda birleştirir; alıcı aynı anda tek iş parçacığından çağrılır.</summary>
    private sealed class ProgressSum(IProgress<ArchiveProgress>? inner, long totalBytes, int fileCount)
    {
        private readonly Lock _lock = new();
        private long _completed;
        private int _files;

        public Part Begin() => new(this);

        private void Advance(long bytes, int files, string? file)
        {
            if (inner is null || (bytes == 0 && files == 0))
                return;
            // Duraklatılan görev alıcının içinde bekler; kilit öbür iş parçacıklarını da bekletir.
            lock (_lock)
            {
                _completed += bytes;
                _files += files;
                inner.Report(new(Math.Min(_completed, totalBytes), totalBytes, file, _files, fileCount));
            }
        }

        public sealed class Part(ProgressSum owner) : IProgress<ArchiveProgress>
        {
            private long _reported;
            private int _files;

            public void Report(ArchiveProgress value)
            {
                var step = Math.Max(0, value.CompletedBytes - _reported);
                var files = value.FileNumber - _files;
                _reported += step;
                _files = value.FileNumber;
                owner.Advance(step, files, value.CurrentItem);
            }
        }
    }

    /// <summary>
    /// Open başarılı olsa bile 7-Zip sorunları arşiv özelliklerinde bildirir (7z.exe'nin "ERRORS:" ve
    /// "WARNINGS:" satırları). Bunları okumazsak eksik ciltli veya yarım indirilmiş arşiv sessizce eksik listelenir.
    /// </summary>
    private List<string> ReadWarnings(IReadOnlyList<string> missingVolumes)
    {
        var warnings = new List<string>();
        var errorFlags = (ArchiveErrorFlags)(ReadArchiveProperty(ItemPropId.ErrorFlags, static v => v.AsUInt64()) ?? 0);
        var warningFlags = (ArchiveErrorFlags)(ReadArchiveProperty(ItemPropId.WarningFlags, static v => v.AsUInt64()) ?? 0);

        warnings.AddRange(DescribeFlags(errorFlags));
        if (ReadArchiveProperty(ItemPropId.Error, static v => v.AsString()) is { Length: > 0 } error)
            warnings.Add(error);
        warnings.AddRange(DescribeFlags(warningFlags & ~errorFlags));
        if (ReadArchiveProperty(ItemPropId.Warning, static v => v.AsString()) is { Length: > 0 } warning)
            warnings.Add(warning);

        if ((errorFlags | warningFlags).HasFlag(ArchiveErrorFlags.UnexpectedEnd) && missingVolumes.Count > 0)
            warnings.Add($"Bulunamayan parça: {string.Join(", ", missingVolumes.Distinct())}");

        return [.. warnings.Distinct()];
    }

    private static IEnumerable<string> DescribeFlags(ArchiveErrorFlags flags)
    {
        if (flags.HasFlag(ArchiveErrorFlags.UnexpectedEnd))
            yield return "Arşiv beklenmedik şekilde bitiyor (eksik parça veya yarım indirme); liste eksik olabilir";
        if (flags.HasFlag(ArchiveErrorFlags.HeadersError))
            yield return "Arşiv başlıkları hatalı";
        if (flags.HasFlag(ArchiveErrorFlags.EncryptedHeadersError))
            yield return "Şifreli başlıklar çözülemedi";
        if (flags.HasFlag(ArchiveErrorFlags.UnavailableStart))
            yield return "Arşivin başı eksik";
        if (flags.HasFlag(ArchiveErrorFlags.UnconfirmedStart))
            yield return "Arşivin başı doğrulanamadı";
        if (flags.HasFlag(ArchiveErrorFlags.DataAfterEnd))
            yield return "Arşivin sonunda fazladan veri var";
        if (flags.HasFlag(ArchiveErrorFlags.UnsupportedMethod))
            yield return "Desteklenmeyen sıkıştırma yöntemi";
        if (flags.HasFlag(ArchiveErrorFlags.UnsupportedFeature))
            yield return "Desteklenmeyen arşiv özelliği";
        if (flags.HasFlag(ArchiveErrorFlags.DataError))
            yield return "Veri hatası";
        if (flags.HasFlag(ArchiveErrorFlags.CrcError))
            yield return "CRC hatası";
    }

    private List<ArchiveEntry> ReadEntries()
    {
        _archive.GetNumberOfItems(out var count);
        var entries = new List<ArchiveEntry>((int)count);
        var fallbackName = DefaultItemName(ArchivePath);

        for (uint i = 0; i < count; i++)
        {
            var path = ReadProperty(i, ItemPropId.Path, static v => v.AsString())
                ?? ReadProperty(i, ItemPropId.Name, static v => v.AsString());
            if (string.IsNullOrEmpty(path))
                path = count == 1 ? fallbackName : $"[{i}]";

            entries.Add(new ArchiveEntry(
                Index: (int)i,
                Path: ArchiveEntry.NormalizePath(path),
                IsDirectory: ReadProperty(i, ItemPropId.IsDir, static v => v.AsBool()) ?? false,
                Size: (long)(ReadProperty(i, ItemPropId.Size, static v => v.AsUInt64()) ?? 0),
                PackedSize: (long?)ReadProperty(i, ItemPropId.PackSize, static v => v.AsUInt64()),
                Modified: ReadProperty(i, ItemPropId.MTime, static v => v.AsFileTime()),
                Crc: (uint?)ReadProperty(i, ItemPropId.Crc, static v => v.AsUInt64()),
                Method: ReadProperty(i, ItemPropId.Method, static v => v.AsString()),
                IsEncrypted: ReadProperty(i, ItemPropId.Encrypted, static v => v.AsBool()) ?? false,
                IsSymlink: !string.IsNullOrEmpty(ReadProperty(i, ItemPropId.SymLink, static v => v.AsString())),
                Block: (int?)ReadProperty(i, ItemPropId.Block, static v => v.AsUInt64())));
        }
        return entries;
    }

    private unsafe T? ReadProperty<T>(uint index, uint propId, Func<PropVariant, T?> map)
    {
        PropVariant value = default;
        try
        {
            return _archive.GetProperty(index, propId, &value) == HResult.S_OK ? map(value) : default;
        }
        finally
        {
            NativeMethods.PropVariantClear(&value);
        }
    }

    private unsafe T? ReadArchiveProperty<T>(uint propId, Func<PropVariant, T?> map)
    {
        PropVariant value = default;
        try
        {
            return _archive.GetArchiveProperty(propId, &value) == HResult.S_OK ? map(value) : default;
        }
        finally
        {
            NativeMethods.PropVariantClear(&value);
        }
    }

    /// <summary>gz/xz gibi tek dosyalık formatlarda içerideki dosyanın adı yoksa arşiv adından türetilir.</summary>
    private static string DefaultItemName(string archivePath)
    {
        var name = Path.GetFileName(archivePath);
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext switch
        {
            ".tgz" or ".tbz2" or ".txz" or ".tzst" => Path.ChangeExtension(name, ".tar"),
            ".gz" or ".bz2" or ".xz" or ".zst" or ".lz4" or ".br" or ".lzma" or ".z" => name[..^ext.Length],
            _ => name + "~",
        };
    }

    private static ArchiveFormat FormatFromHandler(string handler)
    {
        foreach (var format in Enum.GetValues<ArchiveFormat>())
        {
            if (SevenZipLibrary.HandlerName(format) is { } name && name.Equals(handler, StringComparison.OrdinalIgnoreCase))
                return format;
        }
        return ArchiveFormat.Unknown;
    }

    private static void Release(IInArchive? archive)
    {
        if ((object?)archive is ComObject comObject)
            comObject.FinalRelease();
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _archive.Close();
            Release(_archive);
            await _file.DisposeAsync().ConfigureAwait(false);
            foreach (var volume in _volumes)
                await volume.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}
