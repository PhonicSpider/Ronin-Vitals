using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>How old a file must be to be listed.</summary>
public sealed record AgeChoice(string Label, int Years)
{
    public override string ToString() => Label;
}

/// <summary>How big a file must be to be listed.</summary>
public sealed record SizeChoice(string Label, long Bytes)
{
    public override string ToString() => Label;
}

/// <summary>Lists big files that have not been written to for a long time. Windows keeps no last-opened date, so it goes by the last write.</summary>
public sealed partial class OldAndUnusedPanel : AnalyzerPanelBase
{
    private const int MaxRows = 100;
    private readonly Func<DateTime> _utcNow;

    [ObservableProperty] private IReadOnlyList<FileRow> _rows = [];
    [ObservableProperty] private AgeChoice _selectedAge;
    [ObservableProperty] private SizeChoice _selectedSize;
    [ObservableProperty] private FileRow? _selectedRow;

    public OldAndUnusedPanel(AnalyzerContext context, Func<DateTime>? utcNow = null) : base(context, "Old and unused")
    {
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _selectedAge = AgeChoices[1];
        _selectedSize = SizeChoices[1];
        Loading = RefreshAsync();
    }

    public IReadOnlyList<AgeChoice> AgeChoices { get; } = [new("1 year", 1), new("2 years", 2), new("5 years", 5)];

    public IReadOnlyList<SizeChoice> SizeChoices { get; } =
        [new("Any size", 0), new("10 MB or more", 10L * 1024 * 1024), new("100 MB or more", 100L * 1024 * 1024), new("1 GB or more", 1024L * 1024 * 1024)];

    public string Note => "Windows does not record when a file was last opened, so this goes by the last time each file was written to.";

    // Ctrl+click on the picked chip can clear it. A choice is always needed, so the last one is kept.
    partial void OnSelectedAgeChanged(AgeChoice? oldValue, AgeChoice newValue)
    {
        if (newValue is null) SelectedAge = oldValue!;
        else Loading = RefreshAsync();
    }

    partial void OnSelectedSizeChanged(SizeChoice? oldValue, SizeChoice newValue)
    {
        if (newValue is null) SelectedSize = oldValue!;
        else Loading = RefreshAsync();
    }

    partial void OnSelectedRowChanged(FileRow? value) => Context.Select(value?.Node);

    private Task RefreshAsync()
    {
        var cutOff = _utcNow().AddYears(-SelectedAge.Years);
        var minimumBytes = SelectedSize.Bytes;
        return ComputeAsync(token => FileRanking.Stale(ScanRoot, cutOff, minimumBytes, MaxRows, token), files =>
        {
            SelectedRow = null;
            Rows = files.Select(file => FileRow.From(file, utc => $"Last changed {FileRow.PlainDate(utc)}")).ToList();
            SummaryText = files.Count == 0
                ? "No files match."
                : $"{files.Count:N0} {(files.Count == 1 ? "file" : "files")}, {SizeText.Describe(files.Sum(file => file.SizeBytes))} together, not written to for {SelectedAge.Label} or more.";
            LogLine($"Found {files.Count:N0} {(files.Count == 1 ? "file" : "files")} not written to for {SelectedAge.Label} or more ({SelectedSize.Label}).");
        });
    }
}
