using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>Says how complete the scan is: what it could not read, what it did not follow, and what is counted bigger than it is here.</summary>
public sealed partial class ScanCoveragePanel : AnalyzerPanelBase
{
    private const int MaxRowsOfEach = 500;

    [ObservableProperty] private IReadOnlyList<ItemRow> _rows = [];
    [ObservableProperty] private ItemRow? _selectedRow;
    [ObservableProperty] private string _note = string.Empty;

    public ScanCoveragePanel(AnalyzerContext context) : base(context, "Scan coverage") => Loading = RefreshAsync();

    partial void OnSelectedRowChanged(ItemRow? value) => Context.Select(value?.Node);

    private Task RefreshAsync() => ComputeAsync(token => ScanCoverage.Of(ScanRoot, token), coverage =>
    {
        Rows = coverage.UnreadableFolders.Take(MaxRowsOfEach).Select(folder => new ItemRow(folder, folder.Name, "Not read", folder.FullPath))
            .Concat(coverage.Links.Take(MaxRowsOfEach).Select(link => new ItemRow(link, link.Name, "Link, not followed", link.FullPath)))
            .ToList();

        var unread = coverage.UnreadableFolders.Count;
        SummaryText = (coverage.IsComplete ? "Windows let the scan read every folder it opened." : $"{ItemRow.Counted(unread, "folder", "folders")} could not be read, so the totals are lower than the truth.")
            + (coverage.Links.Count == 0 ? string.Empty : $" {ItemRow.Counted(coverage.Links.Count, "link", "links")} listed but not followed.");
        if (unread > MaxRowsOfEach || coverage.Links.Count > MaxRowsOfEach) SummaryText += $" Only the first {MaxRowsOfEach} of each are listed.";

        Note = coverage.OnlineOnlyFiles == 0
            ? "Sizes are the space taken on this PC, so compressed and sparse files count for less than their length."
            : $"{ItemRow.Counted(coverage.OnlineOnlyFiles, "file is", "files are")} kept online only. Only what is on this PC is counted; downloading them all would take {Analyzer.SizeText.Describe(coverage.OnlineOnlyBytes)}.";
        LogLine($"Coverage: {unread:N0} unreadable folders, {coverage.Links.Count:N0} links, {coverage.OnlineOnlyFiles:N0} online-only files.");
    });
}
