using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>Lists virtual disks, mail data files, game libraries and node_modules folders, biggest first, with advice on the picked one.</summary>
public sealed partial class BigStoresPanel : AnalyzerPanelBase
{
    private const int MaxRows = 200;
    private IReadOnlyList<BigStore> _stores = [];

    [ObservableProperty] private IReadOnlyList<ItemRow> _rows = [];
    [ObservableProperty] private ItemRow? _selectedRow;
    [ObservableProperty] private string _advice = string.Empty;

    public BigStoresPanel(AnalyzerContext context) : base(context, "Big stores") => Loading = RefreshAsync();

    private const string PickForAdvice = "Pick one to see what it is safe to do with it.";

    partial void OnSelectedRowChanged(ItemRow? value)
    {
        Advice = _stores.FirstOrDefault(store => store.Node == value?.Node)?.Kind.Advice ?? PickForAdvice;
        Context.Select(value?.Node);
    }

    private Task RefreshAsync() => ComputeAsync(token => BigStoreRules.Find(ScanRoot, token), stores =>
    {
        _stores = stores;
        SelectedRow = null;
        Advice = stores.Count == 0 ? string.Empty : PickForAdvice;
        Rows = stores.Take(MaxRows).Select(store => new ItemRow(store.Node, store.Node.Name, Analyzer.SizeText.Describe(store.Node.SizeBytes),
            $"{store.Kind.Title}, {store.Node.FullPath}")).ToList();
        SummaryText = stores.Count == 0
            ? "No virtual disks, mail data files, game libraries or node_modules folders in this scan."
            : $"{ItemRow.Counted(stores.Count, "store", "stores")}, {Analyzer.SizeText.Describe(stores.Sum(store => store.Node.SizeBytes))} together."
                + (stores.Count > MaxRows ? $" The biggest {MaxRows} are listed." : string.Empty);
        LogLine($"Found {stores.Count:N0} virtual disks, mail files, game libraries and node_modules folders.");
    });
}
