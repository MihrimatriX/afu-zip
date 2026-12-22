using System.Runtime.InteropServices;

namespace AfuZip.Core;

/// <summary>Sıkıştırma ayarlarının uyarlandığı donanım: mantıksal işlemci sayısı ve bellek.</summary>
/// <param name="AvailableMemory">Şu an başka programları diske taşımadan kullanılabilecek fiziksel bellek.</param>
public sealed partial record SystemResources(int Threads, long TotalMemory, long AvailableMemory)
{
    /// <summary>
    /// Bir sıkıştırma işinin kullanabileceği bellek. Boş belleğin tamamı alınmaz: Windows'a ve açık programlara pay kalır.
    /// Çok dolu bir makinede de iş yapılabilsin diye toplamın sekizde birinin altına inmez.
    /// </summary>
    public long CompressionBudget =>
        Math.Clamp(AvailableMemory - Math.Min(TotalMemory / 16, 2L << 30), TotalMemory / 8, Math.Max(TotalMemory / 8, TotalMemory / 10 * 8));

    public static SystemResources Current()
    {
        var threads = Math.Max(1, Environment.ProcessorCount);
        if (OperatingSystem.IsWindows())
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (GlobalMemoryStatusEx(ref status))
                return new(threads, (long)status.TotalPhysical, (long)status.AvailablePhysical);
        }

        var info = GC.GetGCMemoryInfo();
        var total = info.TotalAvailableMemoryBytes;
        return new(threads, total, Math.Max(0, total - info.MemoryLoadBytes));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
