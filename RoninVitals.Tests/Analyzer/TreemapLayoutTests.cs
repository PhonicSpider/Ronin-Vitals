using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class TreemapLayoutTests
{
    private static DiskNode Folder(params long[] childSizes)
    {
        var root = new DiskNode { Name = "root", FullPath = @"C:\root", IsDirectory = true };
        for (var index = 0; index < childSizes.Length; index++)
        {
            root.Children.Add(new DiskNode { Name = $"item{index}", FullPath = $@"C:\root\item{index}", SizeBytes = childSizes[index], Parent = root });
        }

        root.SizeBytes = childSizes.Sum();
        return root;
    }

    private static bool Overlap(TreemapTile first, TreemapTile second)
    {
        const double tolerance = 1e-6;
        return first.X < second.X + second.Width - tolerance && second.X < first.X + first.Width - tolerance
            && first.Y < second.Y + second.Height - tolerance && second.Y < first.Y + first.Height - tolerance;
    }

    [Fact]
    public void TileAreasAddUpToTheBoundsWhenEveryItemIsLargeEnoughToShow()
    {
        var tiles = TreemapLayout.Compute(Folder(500, 300, 200, 100, 50, 25), 800, 600);

        Assert.Equal(800d * 600d, tiles.Sum(tile => tile.Width * tile.Height), precision: 3);
    }

    [Fact]
    public void NoTwoTilesOverlapAndEveryTileStaysInsideTheBounds()
    {
        var tiles = TreemapLayout.Compute(Folder(900, 700, 500, 400, 300, 200, 100, 90, 80, 10), 640, 480);

        for (var first = 0; first < tiles.Count; first++)
        {
            Assert.InRange(tiles[first].X, -1e-6, 640);
            Assert.InRange(tiles[first].Y, -1e-6, 480);
            Assert.True(tiles[first].X + tiles[first].Width <= 640 + 1e-6);
            Assert.True(tiles[first].Y + tiles[first].Height <= 480 + 1e-6);
            for (var second = first + 1; second < tiles.Count; second++) Assert.False(Overlap(tiles[first], tiles[second]), $"tiles {first} and {second} overlap");
        }
    }

    [Fact]
    public void EachTilesAreaMatchesItsShareOfTheTotal()
    {
        var tiles = TreemapLayout.Compute(Folder(600, 300, 100), 100, 100);

        var biggest = tiles.Single(tile => tile.Node.Name == "item0");
        Assert.Equal(6000, biggest.Width * biggest.Height, precision: 3);
    }

    [Fact]
    public void AnItemWithNoSizeGetsNoTile()
    {
        var tiles = TreemapLayout.Compute(Folder(100, 0, 50), 300, 200);

        Assert.Equal(2, tiles.Count);
        Assert.DoesNotContain(tiles, tile => tile.Node.SizeBytes == 0);
    }

    [Fact]
    public void TilesComeLargestFirst()
    {
        var tiles = TreemapLayout.Compute(Folder(10, 500, 200, 40), 400, 400);

        Assert.Equal([500, 200, 40, 10], tiles.Select(tile => tile.Node.SizeBytes));
    }

    [Fact]
    public void AnEmptyFolderGivesNoTiles() => Assert.Empty(TreemapLayout.Compute(Folder(), 400, 300));

    [Theory]
    [InlineData(0, 300)]
    [InlineData(400, 0)]
    [InlineData(-5, 300)]
    [InlineData(double.NaN, 300)]
    public void NoRoomGivesNoTiles(double width, double height) => Assert.Empty(TreemapLayout.Compute(Folder(10, 20), width, height));

    [Fact]
    public void OneItemFillsTheWholeArea()
    {
        var tile = Assert.Single(TreemapLayout.Compute(Folder(123), 320, 200));

        Assert.Equal((0d, 0d, 320d, 200d), (tile.X, tile.Y, tile.Width, tile.Height));
    }

    [Fact]
    public void ThousandsOfChildrenAreCappedAndDoNotOverflowTheStack()
    {
        var tiles = TreemapLayout.Compute(Folder(Enumerable.Range(1, 20_000).Select(number => (long)number).ToArray()), 1200, 800);

        Assert.True(tiles.Count <= TreemapLayout.MaxTiles);
        Assert.Equal(20_000, tiles[0].Node.SizeBytes);
    }
}
