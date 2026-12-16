using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>One kind of file: how many there are, the space they take, and their share of all the files in the scan.</summary>
public sealed record FileTypeRow(string Extension, string FilesText, string SizeText, double ShareFraction)
{
    public string AutomationName => $"{Extension}, {FilesText}, {SizeText}, {ShareDescription()} of all files";

    private string ShareDescription()
    {
        var percent = Math.Round(ShareFraction * 100, MidpointRounding.AwayFromZero);
        return percent < 1 ? "under 1 percent" : $"{percent:0} percent";
    }
}

/// <summary>Shows how much space each kind of file takes, biggest first.</summary>
public sealed partial class FileTypesPanel : AnalyzerPanelBase
{
    public const int MaxRows = 100;

    [ObservableProperty] private IReadOnlyList<FileTypeRow> _rows = [];

    public FileTypesPanel(AnalyzerContext context) : base(context, "File types") => Loading = RefreshAsync();

    private Task RefreshAsync() => ComputeAsync(_ => DiskAnalysis.ExtensionBreakdown(ScanRoot), stats =>
    {
        var totalBytes = stats.Sum(stat => stat.TotalBytes);
        Rows = stats.Take(MaxRows).Select(stat => new FileTypeRow(
            stat.Extension,
            stat.FileCount == 1 ? "1 file" : $"{stat.FileCount:N0} files",
            stat.SizeDisplay,
            totalBytes > 0 ? (double)stat.TotalBytes / totalBytes : 0)).ToList();
        SummaryText = stats.Count == 0
            ? "No files in this scan."
            : stats.Count > MaxRows
                ? $"Showing the {MaxRows} biggest of {stats.Count:N0} kinds of file."
                : $"{stats.Count:N0} {(stats.Count == 1 ? "kind" : "kinds")} of file.";
        LogLine($"Added up the files by type: {stats.Count:N0} {(stats.Count == 1 ? "kind" : "kinds")}.");
    });
}
