using System.Diagnostics;
using System.Text;
using AfuZip.Core;

namespace AfuZip.Engine.Zpaq;

/// <summary>
/// Paketteki ya da sistemdeki zpaqfranz / zpaq ikilisini bulur ve güvenli biçimde çalıştırır.
/// Etkileşimli parola sorusunda kilitlenmemek için stdin her zaman kapatılır.
/// </summary>
public static class ZpaqExecutable
{
    public static IEnumerable<string> CandidatePaths(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            yield return explicitPath;

        if (Environment.GetEnvironmentVariable("AFUZIP_ZPAQ_EXE") is { Length: > 0 } fromEnv)
            yield return fromEnv;

        string[] names = OperatingSystem.IsWindows()
            ? ["zpaqfranz.exe", "zpaq.exe"]
            : ["zpaqfranz", "zpaq"];

        foreach (var name in names)
            yield return Path.Combine(AppContext.BaseDirectory, name);

        if (Environment.GetEnvironmentVariable("PATH") is { Length: > 0 } pathEnv)
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                foreach (var name in names)
                    yield return Path.Combine(dir, name);
            }
        }
    }

    public static string? TryFind(string? explicitPath = null)
    {
        foreach (var candidate in CandidatePaths(explicitPath))
        {
            try
            {
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }
        return null;
    }

    public static bool IsZpaqFranz(string executablePath) =>
        Path.GetFileNameWithoutExtension(executablePath).Contains("franz", StringComparison.OrdinalIgnoreCase);

    internal static async Task<ProcessResult> RunAsync(
        string executablePath,
        IEnumerable<string> arguments,
        string? workingDirectory = null,
        Action<string>? onLine = null,
        CancellationToken ct = default)
    {
        var info = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (!string.IsNullOrEmpty(workingDirectory))
            info.WorkingDirectory = workingDirectory;
        foreach (var arg in arguments)
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info)
            ?? throw new IOException($"ZPAQ motoru başlatılamadı: {executablePath}");
        process.StandardInput.Close();

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        using var cancel = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        });

        var outTask = ReadLinesAsync(process.StandardOutput, stdout, onLine);
        var errTask = ReadLinesAsync(process.StandardError, stderr, onLine);
        await Task.WhenAll(outTask, errTask, process.WaitForExitAsync(CancellationToken.None)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    internal static async Task<MemoryStream> RunToMemoryAsync(
        string executablePath,
        IEnumerable<string> arguments,
        CancellationToken ct = default)
    {
        var info = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in arguments)
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info)
            ?? throw new IOException($"ZPAQ motoru başlatılamadı: {executablePath}");
        process.StandardInput.Close();

        using var cancel = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        });

        var ms = new MemoryStream();
        var copyTask = process.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        var errTask = process.StandardError.ReadToEndAsync(ct);
        await Task.WhenAll(copyTask, errTask, process.WaitForExitAsync(CancellationToken.None)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        if (process.ExitCode != 0)
        {
            ms.Dispose();
            var err = await errTask.ConfigureAwait(false);
            if (LooksLikePasswordError(err))
                throw new ArchivePasswordException("ZPAQ arşivi şifreli veya parola yanlış.", wasProvided: true);
            throw new IOException($"ZPAQ girdisi açılamadı (kod {process.ExitCode}): {err.Trim()}");
        }

        ms.Position = 0;
        return ms;
    }

    internal static bool LooksLikePasswordError(string output) =>
        output.Contains("AES-encrypted", StringComparison.OrdinalIgnoreCase) ||
        output.Contains("Password required", StringComparison.OrdinalIgnoreCase) ||
        output.Contains("password incorrect", StringComparison.OrdinalIgnoreCase) ||
        output.Contains("wrong key", StringComparison.OrdinalIgnoreCase) ||
        output.Contains("Enter AES password", StringComparison.OrdinalIgnoreCase) ||
        output.Contains("Use -key", StringComparison.OrdinalIgnoreCase);

    private static async Task ReadLinesAsync(StreamReader reader, StringBuilder buffer, Action<string>? onLine)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            buffer.AppendLine(line);
            onLine?.Invoke(line);
        }
    }

    internal sealed record ProcessResult(int ExitCode, string StdOut, string StdErr)
    {
        public string Combined => string.IsNullOrEmpty(StdErr) ? StdOut : $"{StdOut}\n{StdErr}";
    }
}
