namespace RoninVitals.Analyzer;

/// <summary>What a tool is given when it opens: the scan to work on, a way to point at a result in the tree, the shared log, and a token that is cancelled when the tool closes.</summary>
/// <param name="ScanRoot">The finished scan, or null when none has run yet.</param>
/// <param name="Select">Selects a file or folder in the results tree. Null clears the selection.</param>
public sealed record AnalyzerContext(DiskNode? ScanRoot, Action<DiskNode?> Select, IAnalyzerLog Log, CancellationToken CancellationToken)
{
    /// <summary>The signed-in person's Downloads folder, or null when Windows won't say where it is.</summary>
    public string? DownloadsFolder { get; init; }
}
