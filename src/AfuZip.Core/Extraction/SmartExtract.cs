using System.Text.RegularExpressions;

namespace AfuZip.Core;

/// <summary>
/// "Buraya akıllı çıkar": arşivin tek bir kök klasörü (veya tek dosyası) varsa doğrudan hedefe çıkarır;
/// birden fazla kök öğe varsa dağılmasın diye arşiv adıyla yeni bir klasör açar.
/// </summary>
public static partial class SmartExtract
{
    private static readonly string[] CompoundExtensions =
        [".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst", ".tar.lz4", ".tar.br", ".tar.lzma", ".tar.z"];

    public static string ResolveDestination(string archiveFileName, IEnumerable<ArchiveEntry> entries, string baseDirectory)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (TopLevel(entry.Path) is { } top)
                roots.Add(top);
            if (roots.Count > 1)
                break;
        }

        if (roots.Count == 1)
        {
            var only = Path.Combine(baseDirectory, SafePath.SanitizeSegment(roots.First()));
            if (!File.Exists(only) && !Directory.Exists(only))
                return baseDirectory;
        }

        return UniqueDirectory(Path.Combine(baseDirectory, SafePath.SanitizeSegment(ArchiveStem(archiveFileName))));
    }

    /// <summary>"Arşiv adıyla klasöre çıkar": her zaman yeni bir klasör (varsa "ad (2)").</summary>
    public static string FolderFor(string archiveFileName, string baseDirectory) =>
        UniqueDirectory(Path.Combine(baseDirectory, SafePath.SanitizeSegment(ArchiveStem(archiveFileName))));

    /// <summary>
    /// Çıkarma hiçbir dosya yazamadan biterse (yanlış parola, iptal, bozuk arşiv) bu iş için açılan klasörün boş
    /// iskeletini siler; yoksa sonraki deneme "ad (2)" olurdu. İçinde tek bir dosya bile varsa hiçbir şeye dokunmaz.
    /// </summary>
    /// <param name="newFolder">Bu iş için açılan klasör; kullanıcının seçtiği ya da önceden var olan bir klasörse null.</param>
    public static async Task<ExtractionResult> CleanUpOnFailureAsync(string? newFolder, Func<Task<ExtractionResult>> extract)
    {
        try
        {
            var result = await extract().ConfigureAwait(false);
            if (result.Extracted == 0 && result.Failed.Count > 0)
                RemoveEmpty(newFolder);
            return result;
        }
        catch
        {
            RemoveEmpty(newFolder);
            throw;
        }
    }

    private static void RemoveEmpty(string? folder)
    {
        try
        {
            if (folder is null || !Directory.Exists(folder) || Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any())
                return;
            // Alttan yukarı ve özyinelemesiz: araya bir dosya girerse silme başarısız olur, dosya kalır.
            foreach (var directory in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                Directory.Delete(directory);
            Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>"yedek.tar.gz" → "yedek", "film.part1.rar" → "film", "proje.7z.001" → "proje".</summary>
    public static string ArchiveStem(string archiveFileName)
    {
        var name = Path.GetFileName(archiveFileName);
        name = VolumeSuffix().Replace(name, "");

        foreach (var compound in CompoundExtensions)
        {
            if (name.EndsWith(compound, StringComparison.OrdinalIgnoreCase))
                return Fallback(name[..^compound.Length]);
        }

        return Fallback(Path.GetFileNameWithoutExtension(name));

        static string Fallback(string stem) => string.IsNullOrWhiteSpace(stem) ? "arşiv" : stem;
    }

    private static string? TopLevel(string path)
    {
        foreach (var segment in path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment != ".")
                return segment;
        }
        return null;
    }

    private static string UniqueDirectory(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path))
            return path;
        for (var i = 2; ; i++)
        {
            var candidate = $"{path} ({i})";
            if (!Directory.Exists(candidate) && !File.Exists(candidate))
                return candidate;
        }
    }

    // ".part1.rar", ".part01.rar" ve ".001" gibi cilt ekleri; ".7z.001"de önce .001, sonra .7z düşer.
    [GeneratedRegex(@"(\.part0*1\.rar|\.\d{3})$", RegexOptions.IgnoreCase)]
    private static partial Regex VolumeSuffix();
}
