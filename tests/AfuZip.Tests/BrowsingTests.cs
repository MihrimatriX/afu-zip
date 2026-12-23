using System.Globalization;

namespace AfuZip.Tests;

public class ArchiveTreeTests
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static ArchiveEntry File(int i, string path, long size, long? packed = null, int day = 1) =>
        new(i, path, false, size, packed ?? size / 2, new DateTimeOffset(2026, 10, day, 12, 0, 0, TimeSpan.Zero));

    private static ArchiveTree Sample() => new(
    [
        File(0, "proje/src/Program.cs", 1000),
        File(1, "proje/src/Yardımcı.cs", 300),
        File(2, "proje/README.md", 50, day: 5),
        new ArchiveEntry(3, "proje/boş/", true, 0),
        File(4, "kök.txt", 10),
        File(5, "proje/src/dosya10.txt", 1),
        File(6, "proje/src/dosya2.txt", 1),
    ], Turkish);

    [Fact]
    public void ImplicitFolders_AreCreatedFromFilePaths()
    {
        var tree = Sample();
        Assert.True(tree.FolderExists("proje/src"));
        Assert.Equal(["proje"], tree.Children("").Where(i => i.IsFolder).Select(i => i.Name));
        Assert.Equal(["boş", "src"], tree.Root.Children.Single().Children.Select(n => n.Name));
    }

    [Fact]
    public void SolidArchive_FolderPackedSizeIsHidden()
    {
        // Solid 7z: bloğun sıkışık boyutu yalnızca ilk dosyada; klasör toplamı "%8284" gibi anlamsız oranlar üretiyordu.
        var tree = new ArchiveTree(
        [
            new ArchiveEntry(0, "assets/logo.svg", false, 1400, 112_000, Block: 0),
            new ArchiveEntry(1, "kapak.png", false, 120_000, null, Block: 0),
            new ArchiveEntry(2, "README.md", false, 257, null, Block: 0),
            new ArchiveEntry(3, "tek.bin", false, 5000, 4000, Block: 1),
        ], Turkish);
        var assets = tree.Children("").Single(i => i.IsFolder);
        Assert.Null(assets.PackedSize);
        Assert.Null(assets.Ratio);
        Assert.Equal(1400, assets.Size);
        Assert.Null(tree.Children("assets").Single().PackedSize);
        // Tek dosyalı blokta boyut dosyanın kendisidir ve gösterilir.
        Assert.Equal(4000, tree.Children("").Single(i => i.Name == "tek.bin").PackedSize);
    }

    [Fact]
    public void FolderStats_AggregateDescendants()
    {
        var tree = Sample();
        var src = tree.StatsOf("proje/src");
        Assert.Equal(4, src.Files);
        Assert.Equal(1302, src.Size);
        Assert.Equal(1352, tree.StatsOf("proje").Size);
        Assert.Equal(1362, tree.StatsOf("").Size);
        Assert.Equal(0, tree.StatsOf("proje/boş").Files);
    }

    [Fact]
    public void Children_FoldersFirstAndNaturalNameOrder()
    {
        var names = Sample().Children("proje/src").Select(i => i.Name).ToList();
        Assert.Equal(["dosya2.txt", "dosya10.txt", "Program.cs", "Yardımcı.cs"], names);
    }

    [Fact]
    public void Children_SortBySizeDescending_KeepsFoldersOnTop()
    {
        var items = Sample().Children("proje", SortColumn.Size, descending: true);
        Assert.True(items[0].IsFolder && items[1].IsFolder);
        Assert.Equal("src", items[0].Name);   // 1302 bayt
        Assert.Equal("boş", items[1].Name);   // 0 bayt
        Assert.Equal("README.md", items[2].Name);
    }

    [Fact]
    public void Children_SortByType_UsesTheTypeName()
    {
        // Tür adı uzantı sırasından farklı olabilir: "C# kaynağı" (.cs), "Belge" (.txt).
        var tree = new ArchiveTree([File(0, "a.cs", 1), File(1, "b.txt", 1), File(2, "c.cs", 1), File(3, "z/d.txt", 1)], Turkish)
        {
            TypeNameOf = name => name.EndsWith(".cs", StringComparison.Ordinal) ? "C# kaynağı" : "Belge",
        };
        Assert.Equal(["z", "b.txt", "a.cs", "c.cs"], tree.Children("", SortColumn.Type).Select(i => i.Name));
        Assert.Equal(["c.cs", "a.cs", "d.txt", "b.txt"], tree.Search(".", SortColumn.Type, descending: true).Select(i => i.Name));
    }

    // --- Klasör ağacı ------------------------------------------------------------------------------

    private static FolderOutline Outline(IEnumerable<string>? expanded = null) => new(new ArchiveTree(
    [
        File(0, "a/b/c/1.txt", 1),
        File(1, "a/d/2.txt", 1),
        File(2, "ab/3.txt", 1),
        File(3, "e/f/4.txt", 1),
    ], Turkish).Root, "arşiv.7z", expanded);

    private static string[] Show(FolderOutline outline) => [.. outline.Rows.Select(r => new string('-', r.Depth) + r.Name)];

    [Fact]
    public void Outline_RevealOpensOnlyTheAncestors()
    {
        var outline = Outline();
        Assert.Equal(["arşiv.7z", "-a", "-ab", "-e"], Show(outline));

        Assert.Equal("a/b/c", outline.Reveal("a/b/c").Path);
        Assert.Equal(["arşiv.7z", "-a", "--b", "---c", "--d", "-ab", "-e"], Show(outline));
        Assert.False(outline.Rows[3].HasChildren);
        Assert.Equal("ab", outline.Reveal("ab").Path); // "a" ile başlaması onu a'nın altına sokmaz
        Assert.Equal("", outline.Reveal("").Path);
        Assert.Equal("e", outline.Reveal("e/yok/böyle").Path); // silinmiş klasör: en yakın üst klasör
        Assert.Equal("a/b", outline.ParentOf(outline.Reveal("a/b/c"))!.Path);
        Assert.Null(outline.ParentOf(outline.Rows[0]));
    }

    [Fact]
    public void Outline_ReopensAsItWasLeft_AlsoAfterTheArchiveIsReloaded()
    {
        var outline = Outline();
        outline.Reveal("a/b/c");
        var before = Show(outline);
        var a = outline.Rows[1];
        outline.Collapse(a);
        Assert.False(a.IsExpanded);
        Assert.Equal(["arşiv.7z", "-a", "-ab", "-e"], Show(outline));
        outline.Expand(a);
        Assert.Equal(before, Show(outline));
        Assert.Equal(before, Show(Outline(outline.Expanded)));
    }

    [Fact]
    public void Search_IsCaseInsensitiveWithTurkishRules()
    {
        var tree = Sample();
        Assert.Equal(["Yardımcı.cs"], tree.Search("YARDIMCI").Select(i => i.Name));
        Assert.Contains(tree.Search("src"), i => i.IsFolder && i.Path == "proje/src");
        Assert.Empty(tree.Search("   "));
    }

    [Fact]
    public void CollectIndices_ExpandsSelectedFolders()
    {
        var tree = Sample();
        var src = tree.Children("proje").Single(i => i.Name == "src");
        var readme = tree.Children("proje").Single(i => i.Name == "README.md");

        Assert.Equal([0, 1, 2, 5, 6], tree.CollectIndices([src, readme]));
        Assert.Equal([3], tree.CollectIndices([tree.Children("proje").Single(i => i.Name == "boş")]));
    }
}

public class SmartExtractTests
{
    private static ArchiveEntry E(string path) => new(0, path, path.EndsWith('/'), 1);

    [Theory]
    [InlineData("yedek.tar.gz", "yedek")]
    [InlineData("Belgeler.ZIP", "Belgeler")]
    [InlineData("film.part1.rar", "film")]
    [InlineData("film.part01.rar", "film")]
    [InlineData("proje.7z.001", "proje")]
    [InlineData("kaynak.tar.zst", "kaynak")]
    [InlineData(".7z", "arşiv")]
    public void ArchiveStem_StripsCompoundAndVolumeExtensions(string fileName, string expected) =>
        Assert.Equal(expected, SmartExtract.ArchiveStem(fileName));

    [Fact]
    public void SingleRootFolder_ExtractsIntoBaseDirectory()
    {
        using var temp = new TempDir();
        var dest = SmartExtract.ResolveDestination("x.zip", [E("proje/"), E("proje/a.txt"), E("./proje/b/c.txt")], temp.Path);
        Assert.Equal(temp.Path, dest);
    }

    [Fact]
    public void MultipleRoots_GetArchiveNamedFolder()
    {
        using var temp = new TempDir();
        var dest = SmartExtract.ResolveDestination("fotoğraflar.zip", [E("a.jpg"), E("b.jpg")], temp.Path);
        Assert.Equal(Path.Combine(temp.Path, "fotoğraflar"), dest);
    }

    [Fact]
    public void ExistingTargets_AreNotMergedInto()
    {
        using var temp = new TempDir();
        Directory.CreateDirectory(temp["proje"]);
        Directory.CreateDirectory(temp["x"]);

        // Tek kök ama "proje" zaten var → arşiv adıyla klasör; o da varsa "x (2)".
        var dest = SmartExtract.ResolveDestination("x.zip", [E("proje/a.txt")], temp.Path);
        Assert.Equal(Path.Combine(temp.Path, "x (2)"), dest);
    }
}
