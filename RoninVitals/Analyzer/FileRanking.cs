namespace RoninVitals.Analyzer;

/// <summary>Picks files out of a finished scan by size and age. Read-only.</summary>
public static class FileRanking
{
    /// <summary>The biggest files under <paramref name="scope"/>, biggest first. Equal sizes are listed by path so the order is steady.</summary>
    public static List<DiskNode> Largest(DiskNode scope, int count, CancellationToken cancellationToken = default) =>
        Rank(DiskAnalysis.EnumerateFiles(scope), count, cancellationToken);

    /// <summary>
    /// The biggest files last written before <paramref name="olderThanUtc"/> and at least <paramref name="minimumBytes"/> big.
    /// A file with no recorded write time is left out, because there is no way to tell how old it is.
    /// </summary>
    public static List<DiskNode> Stale(DiskNode scope, DateTime olderThanUtc, long minimumBytes, int count, CancellationToken cancellationToken = default) => Rank(
        DiskAnalysis.EnumerateFiles(scope).Where(file => file.LastWriteUtc != default && file.LastWriteUtc < olderThanUtc && file.SizeBytes >= minimumBytes),
        count,
        cancellationToken);

    private const int FilesPerCancellationCheck = 4096;

    /// <summary>Keeps only the best <paramref name="count"/> files as it goes, so a scan of millions of files never holds more than that many.</summary>
    private static List<DiskNode> Rank(IEnumerable<DiskNode> files, int count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (count <= 0) return [];

        // The queue hands back its worst file first: the smallest, and among equal sizes the one whose path sorts last.
        var worstFirst = Comparer<DiskNode>.Create((left, right) =>
        {
            var bySize = left.SizeBytes.CompareTo(right.SizeBytes);
            return bySize != 0 ? bySize : string.Compare(right.FullPath, left.FullPath, StringComparison.OrdinalIgnoreCase);
        });
        var best = new PriorityQueue<DiskNode, DiskNode>(worstFirst);
        var seen = 0;
        foreach (var file in files)
        {
            if (++seen % FilesPerCancellationCheck == 0) cancellationToken.ThrowIfCancellationRequested();
            best.Enqueue(file, file);
            if (best.Count > count) best.Dequeue();
        }

        var ranked = new List<DiskNode>(best.Count);
        while (best.Count > 0) ranked.Add(best.Dequeue());
        ranked.Reverse();
        return ranked;
    }
}
