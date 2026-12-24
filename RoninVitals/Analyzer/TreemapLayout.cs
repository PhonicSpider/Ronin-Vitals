namespace RoninVitals.Analyzer;

/// <summary>One rectangle in a treemap: the folder or file it stands for and where it sits.</summary>
public sealed record TreemapTile(DiskNode Node, double X, double Y, double Width, double Height)
{
    /// <summary>True for the one tile that stands for every item too small to have its own. Its node is not a real file or folder.</summary>
    public bool IsRest { get; init; }
}

/// <summary>
/// Squarified treemap: sizes become rectangles whose areas match, kept as close to square as it can so small items stay visible.
/// Pure geometry with no drawing types, so it can be tested without a window.
/// </summary>
public static class TreemapLayout
{
    /// <summary>Most tiles laid out at one level. A folder with tens of thousands of items would only make invisible slivers.</summary>
    public const int MaxTiles = 500;

    private const double MinimumSide = 0.5;

    /// <summary>Tiles for the direct children of <paramref name="root"/> that have a size, largest first, filling a box of the given size.</summary>
    public static IReadOnlyList<TreemapTile> Compute(DiskNode root, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width < MinimumSide || height < MinimumSide) return [];

        var children = root.Children
            .Where(child => child.SizeBytes > 0)
            .OrderByDescending(child => child.SizeBytes)
            .ToList();
        if (children.Count == 0) return [];

        // Past the limit, the last tile stands for everything else, so the others keep their true share of the space.
        DiskNode? rest = null;
        if (children.Count > MaxTiles)
        {
            var others = children.Skip(MaxTiles - 1).ToList();
            rest = new DiskNode { Name = $"{others.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} smaller items", SizeBytes = others.Sum(child => child.SizeBytes) };
            children = [.. children.Take(MaxTiles - 1), rest];
        }

        var totalBytes = children.Sum(child => (double)child.SizeBytes);
        var items = children.Select(child => new Item(child, child.SizeBytes / totalBytes * width * height)).ToList();

        var tiles = new List<TreemapTile>(items.Count);
        Squarify(items, new Region(0, 0, width, height), tiles);
        return rest is null ? tiles : tiles.Select(tile => tile.Node == rest ? tile with { IsRest = true } : tile).ToList();
    }

    // Repeatedly takes the next strip of items whose shapes stay closest to square, lays it along the short side, and carries on
    // in what is left. A loop, not recursion, so thousands of items can't overflow the stack.
    private static void Squarify(List<Item> items, Region bounds, List<TreemapTile> tiles)
    {
        var next = 0;
        while (next < items.Count && bounds.Width >= MinimumSide && bounds.Height >= MinimumSide)
        {
            if (items.Count - next == 1)
            {
                tiles.Add(new TreemapTile(items[next].Node, bounds.X, bounds.Y, bounds.Width, bounds.Height));
                return;
            }

            var shortSide = Math.Min(bounds.Width, bounds.Height);
            var rowEnd = next + 1;
            var rowArea = items[next].Area;
            var largest = items[next].Area;
            var smallest = items[next].Area;
            var worstRatio = WorstAspectRatio(rowArea, largest, smallest, shortSide);

            for (var index = next + 1; index < items.Count; index++)
            {
                var area = items[index].Area;
                var candidateArea = rowArea + area;
                var candidateLargest = Math.Max(largest, area);
                var candidateSmallest = Math.Min(smallest, area);
                var candidateRatio = WorstAspectRatio(candidateArea, candidateLargest, candidateSmallest, shortSide);
                if (candidateRatio > worstRatio) break;

                rowEnd = index + 1;
                rowArea = candidateArea;
                largest = candidateLargest;
                smallest = candidateSmallest;
                worstRatio = candidateRatio;
            }

            bounds = LayoutStrip(items, next, rowEnd, rowArea, bounds, tiles);
            next = rowEnd;
        }
    }

    // A wide box gets a column down its left edge; a tall box gets a band along its top. Returns the box that is left.
    private static Region LayoutStrip(List<Item> items, int start, int end, double stripArea, Region bounds, List<TreemapTile> tiles)
    {
        var isWide = bounds.Width >= bounds.Height;
        var shortSide = isWide ? bounds.Height : bounds.Width;
        if (shortSide < MinimumSide) return bounds;

        var thickness = stripArea / shortSide;
        if (!double.IsFinite(thickness) || thickness < MinimumSide) return bounds;

        var position = isWide ? bounds.Y : bounds.X;
        for (var index = start; index < end; index++)
        {
            var length = items[index].Area / thickness;
            tiles.Add(isWide
                ? new TreemapTile(items[index].Node, bounds.X, position, thickness, Math.Max(0, length))
                : new TreemapTile(items[index].Node, position, bounds.Y, Math.Max(0, length), thickness));
            position += length;
        }

        // Clamped so rounding drift can't leave a negative size.
        return isWide
            ? new Region(bounds.X + thickness, bounds.Y, Math.Max(0, bounds.Width - thickness), bounds.Height)
            : new Region(bounds.X, bounds.Y + thickness, bounds.Width, Math.Max(0, bounds.Height - thickness));
    }

    // The worst shape in a strip is its largest or its smallest item, so only those two need checking.
    private static double WorstAspectRatio(double stripArea, double largestArea, double smallestArea, double shortSide)
    {
        if (stripArea <= 0 || shortSide <= 0) return double.MaxValue;

        var areaSquared = stripArea * stripArea;
        var sideSquared = shortSide * shortSide;
        return Math.Max(sideSquared * largestArea / areaSquared, areaSquared / (sideSquared * smallestArea));
    }

    private sealed record Item(DiskNode Node, double Area);

    private readonly record struct Region(double X, double Y, double Width, double Height);
}
