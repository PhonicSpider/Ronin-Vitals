using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>Lists the biggest files in the scan. Picking one points at it in the results tree.</summary>
public sealed partial class LargestFilesPanel : AnalyzerPanelBase
{
    [ObservableProperty] private IReadOnlyList<FileRow> _rows = [];
    [ObservableProperty] private int _selectedCount = 50;
    [ObservableProperty] private FileRow? _selectedRow;

    public LargestFilesPanel(AnalyzerContext context) : base(context, "Largest files") => Loading = RefreshAsync();

    public IReadOnlyList<int> CountChoices { get; } = [10, 25, 50, 100, 250];

    partial void OnSelectedCountChanged(int value) => Loading = RefreshAsync();

    partial void OnSelectedRowChanged(FileRow? value) => Context.Select(value?.Node);

    private Task RefreshAsync()
    {
        var count = SelectedCount;
        return ComputeAsync(token => FileRanking.Largest(ScanRoot, count, token), files =>
        {
            SelectedRow = null;
            Rows = files.Select(file => FileRow.From(file, FileRow.PlainDate)).ToList();
            SummaryText = files.Count == 0
                ? "No files in this scan."
                : $"{files.Count:N0} {(files.Count == 1 ? "file" : "files")}, {SizeText.Describe(files.Sum(file => file.SizeBytes))} together.";
            LogLine($"Listed the {files.Count:N0} largest {(files.Count == 1 ? "file" : "files")}.");
        });
    }
}
