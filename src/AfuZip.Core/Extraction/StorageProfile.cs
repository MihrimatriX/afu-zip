using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AfuZip.Core;

/// <summary>
/// Bir yolun bulunduğu sürücüde aynı anda birçok yerden okumak/yazmak hızlandırır mı? SSD'de evet; dönen diskte kafa
/// gidip geldiği için aynı iş tek sırayla yapıldığından yavaş sürer. Bilinmeyen durumlarda (ağ, USB) hayır denir.
/// </summary>
public static partial class StorageProfile
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const int SeekPenaltyProperty = 7;

    public static bool IsFastRandomAccess(string path)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            // Yalnızca harfli yerel sürücüler: "\\sunucu\paylaşım" ve eşlenmiş ağ sürücüleri elenir.
            if (root is not { Length: 3 } || root[1] != ':' || new DriveInfo(root).DriveType != DriveType.Fixed)
                return false;

            // Erişim hakkı 0: sürücü yalnızca sorgulanır, yönetici izni gerekmez.
            using var volume = CreateFile($@"\\.\{root[0]}:", 0, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, 0, 0);
            if (volume.IsInvalid)
                return false;
            var query = new StoragePropertyQuery { PropertyId = SeekPenaltyProperty };
            return DeviceIoControl(volume, IoctlStorageQueryProperty, ref query, Marshal.SizeOf<StoragePropertyQuery>(),
                       out var descriptor, Marshal.SizeOf<SeekPenaltyDescriptor>(), out var returned, 0) &&
                   returned >= Marshal.SizeOf<SeekPenaltyDescriptor>() && descriptor.IncursSeekPenalty == 0;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StoragePropertyQuery
    {
        public int PropertyId;
        public int QueryType; // 0: standart
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SeekPenaltyDescriptor
    {
        public uint Version;
        public uint Size;
        public byte IncursSeekPenalty;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, FileShare share, nint security, FileMode mode, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, ref StoragePropertyQuery input, int inputSize,
        out SeekPenaltyDescriptor output, int outputSize, out int returned, nint overlapped);
}
