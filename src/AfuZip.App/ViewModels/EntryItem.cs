using AfuZip.App.Services;
using AfuZip.Core;
using Microsoft.UI.Xaml.Media;

namespace AfuZip.App.ViewModels;

/// <summary>Listede bir satırın görünümü: <see cref="TreeItem"/>'ı biçimlendirir.</summary>
public sealed class EntryItem(TreeItem item, bool showFullPath = false)
{
    public TreeItem Item => item;
    public ArchiveEntry? Entry => item.Entry;
    public bool IsFolder => item.IsFolder;
    public bool IsFile => !item.IsFolder;
    public string Path => item.Path;
    public string Name => showFullPath ? item.Path.TrimEnd('/') : item.Name;
    public bool IsArchive => item.Entry is { } e && NestedArchive.LooksLikeArchive(e);
    public bool IsEncrypted => item.Entry is { IsEncrypted: true };

    /// <summary>Explorer'da aynı tür dosyanın taşıdığı simge.</summary>
    public ImageSource? Icon => IsFolder ? FileIcons.Folder : FileIcons.For(item.Name);

    public string SizeText => IsFolder
        ? item.Stats is { Files: > 0 } s ? ByteSize.Format(s.Size) : ""
        : ByteSize.Format(item.Size);

    public string TypeText => IsFolder ? FileIcons.FolderType : FileIcons.TypeOf(item.Name);
    public string PackedText => item.PackedSize is { } packed ? ByteSize.Format(packed) : "";
    public string RatioText => ByteSize.FormatRatio(item.Ratio);
    public string MethodText => item.Method ?? "";
    public string ModifiedText => item.Modified?.LocalDateTime.ToString("g") ?? "";
    public string ToolTip => item.Path;

    /// <summary>Ekran okuyucular ve UI Automation liste öğesini bu adla okur (yoksa sınıf adı okunur).</summary>
    public override string ToString() => Name;
}

/// <summary>Breadcrumb'da bir parça: hangi seviyedeki (iç içe arşiv) hangi klasör.</summary>
public sealed record BreadcrumbSegment(string Label, int Level, string Folder)
{
    public override string ToString() => Label;
}
