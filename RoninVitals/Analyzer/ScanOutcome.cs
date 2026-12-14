namespace RoninVitals.Analyzer;

/// <summary>A finished scan: the tree, which engine made it, how long it took and how many files and folders are in it.</summary>
public sealed record ScanOutcome(DiskNode Root, string EngineName, TimeSpan Elapsed, long ItemCount);
