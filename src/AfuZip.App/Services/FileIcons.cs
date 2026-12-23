using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AfuZip.App.Services;

/// <summary>
/// Windows'un dosya türü simgeleri ve adları: listedeki .docx, Explorer'dakiyle aynı simgeyi ve aynı "Tür" adını taşır.
/// İkisi de uzantıdan bulunur (dosyanın diskte olması gerekmez) ve saklanır. Simgeler yalnızca arayüz thread'inden istenir.
/// </summary>
internal static unsafe partial class FileIcons
{
    private const int Size = 16;

    private static readonly Dictionary<(string Key, double Scale), ImageSource?> Cache = [];

    private static readonly ConcurrentDictionary<string, string> TypeNames = [];

    /// <summary>Pencerenin ölçeği (1 = %100). Simgeler o ölçekte net görünecek boyda alınır.</summary>
    public static double Scale { get; set; } = 1;

    public static ImageSource? Folder => Get("klasör", "klasör", isFolder: true);

    /// <param name="name">Dosya adı ya da yolu; yalnızca uzantısına bakılır.</param>
    public static ImageSource? For(string name)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return Get(extension, "dosya" + extension, isFolder: false);
    }

    /// <summary>"Metin Belgesi", "PNG Dosyası" (Windows'un dilinde).</summary>
    public static string TypeOf(string name)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return TypeNames.GetOrAdd(extension, static e => ReadType("dosya" + e, isFolder: false));
    }

    public static string FolderType { get; } = ReadType("klasör", isFolder: true);

    private static string ReadType(string name, bool isFolder)
    {
        var info = default(ShFileInfo);
        return SHGetFileInfoW(name, Attributes(isFolder), &info, (uint)sizeof(ShFileInfo), GetTypeName | UseFileAttributes) == 0
            ? ""
            : new string(info.TypeName);
    }

    private static uint Attributes(bool isFolder) => isFolder ? 0x10u /* FILE_ATTRIBUTE_DIRECTORY */ : 0x80u /* FILE_ATTRIBUTE_NORMAL */;

    private static ImageSource? Get(string key, string name, bool isFolder)
    {
        if (!Cache.TryGetValue((key, Scale), out var icon))
            Cache[(key, Scale)] = icon = Load(name, isFolder);
        return icon;
    }

    private static WriteableBitmap? Load(string name, bool isFolder)
    {
        // Sistemin küçük simgesi ekranın ölçeğine yetmiyorsa (ör. ikinci ekran %200) büyüğü alınıp küçültülür.
        return Load(name, isFolder, SmallIcon, (int)Math.Ceiling(Size * Scale)) ?? Load(name, isFolder, LargeIcon, 0);
    }

    private static WriteableBitmap? Load(string name, bool isFolder, uint which, int minimum)
    {
        var info = default(ShFileInfo);
        if (SHGetFileInfoW(name, Attributes(isFolder), &info, (uint)sizeof(ShFileInfo), GetIcon | UseFileAttributes | which) == 0 || info.Icon == 0)
            return null;
        try
        {
            var size = Measure(info.Icon);
            return size > 0 && size >= minimum ? Draw(info.Icon, size) : null;
        }
        finally
        {
            DestroyIcon(info.Icon);
        }
    }

    private static int Measure(nint icon)
    {
        if (!GetIconInfo(icon, out var info))
            return 0;
        var bitmap = default(BitmapHeader);
        var read = GetObjectW(info.Color != 0 ? info.Color : info.Mask, sizeof(BitmapHeader), &bitmap);
        DeleteObject(info.Color);
        DeleteObject(info.Mask);
        return read > 0 ? bitmap.Width : 0;
    }

    /// <summary>Simgeyi saydam zemine çizer: çıkan pikseller XAML'in beklediği biçimdedir (BGRA, alfa ile çarpılmış).</summary>
    private static WriteableBitmap? Draw(nint icon, int size)
    {
        var pixels = Render(icon, size, DrawNormal);
        if (pixels is null)
            return null;

        // Alfa kanalı olmayan eski simgelerde saydamlık ayrı bir maskededir (siyah: görünür).
        if (!pixels.Where((_, i) => i % 4 == 3).Any(alpha => alpha != 0) && Render(icon, size, DrawMask) is { } mask)
        {
            for (var i = 0; i < pixels.Length; i += 4)
                pixels[i + 3] = mask[i] == 0 ? (byte)255 : (byte)0;
        }

        var bitmap = new WriteableBitmap(size, size);
        using (var stream = bitmap.PixelBuffer.AsStream())
            stream.Write(pixels);
        bitmap.Invalidate();
        return bitmap;
    }

    private static byte[]? Render(nint icon, int size, uint flags)
    {
        var header = new BitmapInfo { Size = 40, Width = size, Height = -size, Planes = 1, BitCount = 32 };
        var dc = CreateCompatibleDC(0);
        void* bits = null;
        var bitmap = CreateDIBSection(dc, &header, 0, &bits, 0, 0);
        if (bitmap == 0)
        {
            DeleteDC(dc);
            return null;
        }
        var previous = SelectObject(dc, bitmap);
        try
        {
            if (!DrawIconEx(dc, 0, 0, icon, size, size, 0, 0, flags))
                return null;
            GdiFlush();
            return new ReadOnlySpan<byte>(bits, size * size * 4).ToArray();
        }
        finally
        {
            SelectObject(dc, previous);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    // --- Win32 -------------------------------------------------------------------------------------

    private const uint GetIcon = 0x100, GetTypeName = 0x400, UseFileAttributes = 0x10, LargeIcon = 0, SmallIcon = 1;
    private const uint DrawMask = 1, DrawNormal = 3;

    private struct ShFileInfo
    {
        public nint Icon;
        public int IconIndex;
        public uint Attributes;
        public fixed char DisplayName[260];
        public fixed char TypeName[80];
    }

    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX, HotspotY;
        public nint Mask, Color;
    }

    private struct BitmapHeader
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPixel;
        public nint Bits;
    }

    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ColorsUsed, ColorsImportant;
        public int Colors;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SHGetFileInfoW(string path, uint attributes, ShFileInfo* info, uint size, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(nint icon, out IconInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);

    [LibraryImport("gdi32.dll")]
    private static partial int GetObjectW(nint handle, int size, void* buffer);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint dc, BitmapInfo* info, uint usage, void** bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint handle);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GdiFlush();
}
