namespace RoninVitals.Analyzer;

public enum AnalyzerTargetKind { Drive, Folder, File }

/// <summary>What the person asked to look at, after the typed text has been checked.</summary>
public sealed record AnalyzerTarget(string FullPath, AnalyzerTargetKind Kind, string DriveRoot);

/// <summary>Exactly one of the two is set: the target to use, or a plain-language reason it can't be used.</summary>
public sealed record AnalyzerPathResult(AnalyzerTarget? Target, string? Problem);
