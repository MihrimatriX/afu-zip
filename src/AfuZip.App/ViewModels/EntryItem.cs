using AfuZip.App.Services;
using AfuZip.Core;
using Microsoft.UI.Xaml.Media;

namespace AfuZip.App.ViewModels;

/// <summary>Listede bir satırın görünümü: <see cref="TreeItem"/>'ı biçimlendirir; en üstte ".." üst klasör satırı olabilir.</summary>
public sealed class EntryItem
{
    private readonly TreeItem _item;
    private readonly bool _showFullPath;

    public EntryItem(TreeItem item, bool showFullPath = false)
    {
        _item = item;
        _showFullPath = showFullPath;
    }

    private EntryItem()
    {
        IsParent = true;
        _item = new TreeItem("..", "..", true, null, null);
    }

    public static EntryItem ParentRow { get; } = new();

    public bool IsParent { get; }
    public TreeItem Item => _item;
    public ArchiveEntry? Entry => _item.Entry;
    public bool IsFolder => _item.IsFolder;
    public bool IsFile => !_item.IsFolder;
    public string Path => _item.Path;
    public string Name => IsParent ? ".." : _showFullPath ? _item.Path.TrimEnd('/') : _item.Name;
    public bool IsArchive => !IsParent && _item.Entry is { } e && NestedArchive.LooksLikeArchive(e);
    public bool IsEncrypted => !IsParent && _item.Entry is { IsEncrypted: true };

    /// <summary>Explorer'da aynı tür dosyanın taşıdığı simge.</summary>
    public ImageSource? Icon => IsParent || IsFolder ? FileIcons.Folder : FileIcons.For(_item.Name);

    public string SizeText => IsParent ? "" : IsFolder
        ? _item.Stats is { Files: > 0 } s ? ByteSize.Format(s.Size) : ""
        : ByteSize.Format(_item.Size);

    public string TypeText => IsParent ? "Üst klasör" : IsFolder ? FileIcons.FolderType : FileIcons.TypeOf(_item.Name);
    public string PackedText => IsParent ? "" : _item.PackedSize is { } packed ? ByteSize.Format(packed) : "";
    public string RatioText => IsParent ? "" : ByteSize.FormatRatio(_item.Ratio);
    public string MethodText => IsParent ? "" : _item.Method ?? "";
    public string ModifiedText => IsParent ? "" : _item.Modified?.LocalDateTime.ToString("g") ?? "";
    public string ToolTip => IsParent ? "Üst klasöre çık (Backspace)" : _item.Path;

    /// <summary>Ekran okuyucular ve UI Automation liste öğesini bu adla okur (yoksa sınıf adı okunur).</summary>
    public override string ToString() => Name;
}

/// <summary>Breadcrumb'da bir parça: hangi seviyedeki (iç içe arşiv) hangi klasör.</summary>
public sealed record BreadcrumbSegment(string Label, int Level, string Folder)
{
    public override string ToString() => Label;
}
