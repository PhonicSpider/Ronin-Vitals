namespace RoninVitals.Analyzer;

/// <summary>How far a scan has got. Items are files and folders found so far.</summary>
public sealed record ScanProgress(long ItemsCounted, long BytesCounted, string CurrentPath);
