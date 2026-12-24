using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>One of the usual Windows space hogs as the list shows it. <see cref="Finding"/> holds the files or folders behind it.</summary>
public sealed record WindowsSpaceRow(WindowsSpaceFinding Finding)
{
    public string Title => Finding.Location.Title;
    public string Explanation => Finding.Location.Explanation;
    public string Advice => Finding.Location.Advice;
    public bool WasFound => Finding.WasFound;
    public string SizeText => Finding.WasFound ? Analyzer.SizeText.Describe(Finding.SizeBytes) : "Not in this scan";
    public string AutomationName => $"{Title}, {SizeText}. {Explanation} {Advice}";
}

/// <summary>Shows what the usual Windows space hogs take in this scan, and what each one is. Picking one points at it in the results tree.</summary>
public sealed partial class WindowsSpacePanel : AnalyzerPanelBase
{
    [ObservableProperty] private IReadOnlyList<WindowsSpaceRow> _rows = [];
    [ObservableProperty] private WindowsSpaceRow? _selectedRow;

    private readonly Func<string, long?>? _restorePointBytes;

    public WindowsSpacePanel(AnalyzerContext context, Func<string, long?>? restorePointBytes = null) : base(context, "Windows space")
    {
        _restorePointBytes = restorePointBytes;
        Loading = RefreshAsync();
    }

    partial void OnSelectedRowChanged(WindowsSpaceRow? value)
    {
        if (value is { Finding.Nodes.Count: > 0 }) Context.Select(value.Finding.Nodes[0]);
    }

    private Task RefreshAsync() => ComputeAsync(_ => WindowsSpaceRules.Find(ScanRoot, _restorePointBytes), findings =>
    {
        // Found places first, biggest first, then the ones this scan does not cover in their usual order.
        Rows = findings.Where(finding => finding.WasFound).OrderByDescending(finding => finding.SizeBytes)
            .Concat(findings.Where(finding => !finding.WasFound))
            .Select(finding => new WindowsSpaceRow(finding))
            .ToList();
        var foundCount = findings.Count(finding => finding.WasFound);
        SummaryText = foundCount == 0
            ? "None of the usual Windows places are in this scan. Scan the whole Windows drive to see them."
            : $"{foundCount} of {findings.Count} usual places are in this scan.";
        LogLine($"Checked {findings.Count} usual Windows places and found {foundCount} in this scan.");
    });
}
