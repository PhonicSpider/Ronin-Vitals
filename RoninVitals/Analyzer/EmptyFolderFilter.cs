namespace RoninVitals.Analyzer;

/// <summary>Works out which rows of the results tree to keep when only empty folders are wanted: each empty folder and every folder above it.</summary>
public static class EmptyFolderFilter
{
    /// <summary>The empty folders and their ancestors. Empty when the scan has no empty folder.</summary>
    public static HashSet<DiskNode> Build(DiskNode root)
    {
        var kept = new HashSet<DiskNode>();
        foreach (var emptyFolder in DiskAnalysis.FindEmptyFolders(root))
        {
            // Stops at the first folder already kept, because everything above it was added with it.
            for (var node = emptyFolder; node is not null && kept.Add(node); node = node.Parent)
            {
            }
        }

        return kept;
    }
}
