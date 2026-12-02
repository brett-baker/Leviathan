namespace Leviathan.SpaceMap.Core.Tests;

/// <summary>The colour per file type and the cushion shading of the space map (spec §14).</summary>
public sealed class ExtensionRankingTests
{
    private static SpaceNode Root(params (string Name, long Size)[] files)
    {
        var root = new SpaceNode(@"D:\", true, 0, DateTimeOffset.UnixEpoch);
        foreach (var (name, size) in files)
        {
            root.Add(new SpaceNode(name, false, size, DateTimeOffset.UnixEpoch, root));
        }

        return root;
    }

    [Fact]
    public void Build_RanksExtensionsByBytes_BiggestFirst()
    {
        var root = Root(("a.mkv", 900), ("b.txt", 10), ("c.MKV", 100), ("d.jpg", 500));

        var ranking = ExtensionRanking.Build(root);

        Assert.Equal([".mkv", ".jpg", ".txt"], ranking.Legend.Select(e => e.Label));
        Assert.Equal(1000, ranking.Legend[0].Bytes);
        Assert.Equal(2, ranking.Legend[0].Files);
    }

    [Fact]
    public void CategoryOf_BeyondTop_SharesTheOtherColour()
    {
        var files = Enumerable.Range(0, ExtensionRanking.Top + 3).Select(i => ($"f.e{i:00}", 1000L - i)).ToArray();
        var root = Root(files);

        var ranking = ExtensionRanking.Build(root);

        Assert.Equal(0, ranking.CategoryOf(root.Children[0]));
        Assert.Equal(ExtensionRanking.OtherCategory, ranking.CategoryOf(root.Children[^1]));
        Assert.Equal("other", ranking.Legend[^1].Label);
        Assert.Equal(3, ranking.Legend[^1].Files);
    }

    [Fact]
    public void CategoryOf_FileWithoutExtension_IsListedAsNone()
    {
        var root = Root(("README", 5));

        Assert.Equal("(none)", ExtensionRanking.Build(root).Legend[0].Label);
    }

    [Fact]
    public void Brightness_LitFromTopLeft_TopLeftEdgeBrighterThanBottomRight()
    {
        var tile = new TileRect(10, 10, 100, 60);

        var topLeft = Cushion.Brightness(tile, 11, 11);
        var bottomRight = Cushion.Brightness(tile, 108, 68);

        Assert.True(topLeft > bottomRight);
    }

    [Fact]
    public void Brightness_StaysInAReadableRange()
    {
        var tile = new TileRect(0, 0, 40, 40);

        for (var y = 0; y < 40; y++)
        {
            for (var x = 0; x < 40; x++)
            {
                var b = Cushion.Brightness(tile, x + 0.5, y + 0.5);
                Assert.InRange(b, 0.45, 1.25);
            }
        }
    }
}
