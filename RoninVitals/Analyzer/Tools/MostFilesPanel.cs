using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>Which files a folder's count covers.</summary>
public sealed record CountingChoice(string Label, bool IncludesSubfolders)
{
    public override string ToString() => Label;
}

/// <summary>Lists the folders holding the most files. Picking one points at it in the results tree.</summary>
public sealed partial class MostFilesPanel : AnalyzerPanelBase
{
    private const int MaxRows = 100;

    [ObservableProperty] private IReadOnlyList<ItemRow> _rows = [];
    [ObservableProperty] private CountingChoice _selectedCounting;
    [ObservableProperty] private ItemRow? _selectedRow;

    public MostFilesPanel(AnalyzerContext context) : base(context, "Most files")
    {
        _selectedCounting = CountingChoices[0];
        Loading = RefreshAsync();
    }

    public IReadOnlyList<CountingChoice> CountingChoices { get; } = [new("Directly in it", false), new("Everything inside", true)];

    // Ctrl+click on the picked chip can clear it. A choice is always needed, so the last one is kept.
    partial void OnSelectedCountingChanged(CountingChoice? oldValue, CountingChoice newValue)
    {
        if (newValue is null) SelectedCounting = oldValue!;
        else Loading = RefreshAsync();
    }

    partial void OnSelectedRowChanged(ItemRow? value) => Context.Select(value?.Node);

    private Task RefreshAsync()
    {
        var includeSubfolders = SelectedCounting.IncludesSubfolders;
        return ComputeAsync(token => FolderRanking.MostFiles(ScanRoot, MaxRows, includeSubfolders, token), folders =>
        {
            SelectedRow = null;
            Rows = folders.Select(entry => new ItemRow(entry.Folder, entry.Folder.Name, ItemRow.Counted(entry.FileCount, "file", "files"),
                $"{Analyzer.SizeText.Describe(entry.Folder.SizeBytes)}, {entry.Folder.FullPath}")).ToList();
            SummaryText = folders.Count == 0 ? "No files in this scan." : $"The {ItemRow.Counted(folders.Count, "folder", "folders")} with the most files.";
            LogLine($"Ranked folders by file count and listed {folders.Count:N0}.");
        });
    }
}
