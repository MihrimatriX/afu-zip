using System.Collections.ObjectModel;
using System.ComponentModel;

namespace AfuZip.Core;

/// <summary>Klasör ağacında görünen bir satır. Girinti ve kılavuz çizgileri <see cref="Depth"/> ile çizilir.</summary>
public sealed class FolderRow : INotifyPropertyChanged
{
    private bool _isExpanded;

    internal FolderRow(FolderNode node, string name, int depth)
    {
        Node = node;
        Name = name;
        Depth = depth;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal FolderNode Node { get; }
    public string Name { get; }
    public string Path => Node.Path;
    public int Depth { get; }
    public bool HasChildren => Node.Children.Count > 0;

    public bool IsExpanded
    {
        get => _isExpanded;
        internal set
        {
            if (_isExpanded == value)
                return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
        }
    }

    /// <summary>Ekran okuyucu satırı bu adla okur.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// Klasör ağacının ekranda görünen hali: yalnızca açık klasörlerin altındakiler, yukarıdan aşağıya düz bir liste.
/// Kapatılan bir klasör yeniden açılınca altındakiler bırakıldığı gibi (açık ya da kapalı) görünür.
/// </summary>
public sealed class FolderOutline
{
    private readonly HashSet<string> _expanded;

    /// <param name="label">Kökün adı (arşivin adı).</param>
    /// <param name="expanded">Açık gelecek klasörler; arşiv düzenlenip yeniden açılınca ağaç kapanmasın diye.</param>
    public FolderOutline(FolderNode root, string label, IEnumerable<string>? expanded = null)
    {
        _expanded = new(expanded ?? [], StringComparer.Ordinal);
        var row = new FolderRow(root, label, 0);
        Rows.Add(row);
        Expand(row);
    }

    public ObservableCollection<FolderRow> Rows { get; } = [];

    public IReadOnlyCollection<string> Expanded => _expanded;

    public void Expand(FolderRow row)
    {
        if (row.IsExpanded || !row.HasChildren)
            return;
        var index = Rows.IndexOf(row);
        if (index >= 0)
            Insert(row, index + 1);
    }

    public void Collapse(FolderRow row)
    {
        if (!row.IsExpanded)
            return;
        row.IsExpanded = false;
        _expanded.Remove(row.Path);
        var first = Rows.IndexOf(row) + 1;
        while (first < Rows.Count && Rows[first].Depth > row.Depth)
            Rows.RemoveAt(first);
    }

    public FolderRow? ParentOf(FolderRow row)
    {
        for (var i = Rows.IndexOf(row) - 1; i >= 0; i--)
        {
            if (Rows[i].Depth < row.Depth)
                return Rows[i];
        }
        return null;
    }

    /// <summary>Klasörün satırı; görünmüyorsa üst klasörleri açılır. Böyle bir klasör yoksa en yakın üst klasör.</summary>
    public FolderRow Reveal(string path)
    {
        var row = Rows[0];
        while (row.Path != path)
        {
            var next = row.Node.Children.FirstOrDefault(c => path == c.Path || path.StartsWith(c.Path + "/", StringComparison.Ordinal));
            if (next is null)
                break;
            Expand(row);
            row = Rows.Skip(Rows.IndexOf(row) + 1).First(r => ReferenceEquals(r.Node, next));
        }
        return row;
    }

    private int Insert(FolderRow row, int at)
    {
        row.IsExpanded = true;
        _expanded.Add(row.Path);
        foreach (var child in row.Node.Children)
        {
            var added = new FolderRow(child, child.Name, row.Depth + 1);
            Rows.Insert(at++, added);
            if (added.HasChildren && _expanded.Contains(added.Path))
                at = Insert(added, at);
        }
        return at;
    }
}
