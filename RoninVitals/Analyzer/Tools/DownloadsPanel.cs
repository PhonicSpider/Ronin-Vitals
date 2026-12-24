using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>Which downloads to list. A null kind lists all of them.</summary>
public sealed record DownloadKindChoice(string Label, DownloadKind? Kind)
{
    public override string ToString() => Label;
}

/// <summary>Lists installers, disc images and archives in the signed-in person's Downloads, oldest first.</summary>
public sealed partial class DownloadsPanel : AnalyzerPanelBase
{
    private const int MaxRows = 200;

    [ObservableProperty] private IReadOnlyList<ItemRow> _rows = [];
    [ObservableProperty] private DownloadKindChoice _selectedKind;
    [ObservableProperty] private ItemRow? _selectedRow;

    public DownloadsPanel(AnalyzerContext context) : base(context, "Downloads")
    {
        _selectedKind = KindChoices[0];
        Loading = RefreshAsync();
    }

    public IReadOnlyList<DownloadKindChoice> KindChoices { get; } =
        [new("All", null), new("Installers", DownloadKind.Installer), new("Disc images", DownloadKind.DiscImage), new("Archives", DownloadKind.Archive)];

    partial void OnSelectedKindChanged(DownloadKindChoice? oldValue, DownloadKindChoice newValue)
    {
        if (newValue is null) SelectedKind = oldValue!;
        else Loading = RefreshAsync();
    }

    partial void OnSelectedRowChanged(ItemRow? value) => Context.Select(value?.Node);

    private Task RefreshAsync()
    {
        var kind = SelectedKind.Kind;
        var downloads = Context.DownloadsFolder;
        return ComputeAsync(token =>
        {
            var scope = downloads is null ? null : DownloadsRules.FindScope(ScanRoot, downloads);
            var found = scope is null ? null : DownloadsRules.Find(scope, token).Where(file => kind is null || file.Kind == kind).ToList();
            return found;
        }, found =>
        {
            SelectedRow = null;
            if (found is null)
            {
                Rows = [];
                SummaryText = downloads is null
                    ? "Vitals couldn't find the signed-in person's Downloads folder."
                    : $"This scan does not include Downloads. Scan {downloads} or the drive it is on.";
                return;
            }

            Rows = found.Take(MaxRows).Select(file => new ItemRow(file.Node, file.Node.Name, Analyzer.SizeText.Describe(file.Node.SizeBytes),
                file.Node.LastWriteUtc == default ? "Date not known" : $"Last changed {FileRow.PlainDate(file.Node.LastWriteUtc)}")).ToList();
            SummaryText = found.Count == 0
                ? "No installers, disc images or archives in Downloads."
                : $"{ItemRow.Counted(found.Count, "file", "files")}, {Analyzer.SizeText.Describe(found.Sum(file => file.Node.SizeBytes))} together, oldest first."
                    + (found.Count > MaxRows ? $" The oldest {MaxRows} are listed." : string.Empty);
            LogLine($"Found {found.Count:N0} installers, disc images and archives in Downloads.");
        });
    }
}
