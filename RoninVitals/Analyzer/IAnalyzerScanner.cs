namespace RoninVitals.Analyzer;

/// <summary>Scans a drive or folder. A seam so screens can be tested without touching a disk.</summary>
public interface IAnalyzerScanner
{
    Task<ScanOutcome> ScanAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);
}
