using CommunityToolkit.Mvvm.ComponentModel;
using RoninVitals.Services;

namespace RoninVitals.Analyzer.Tools;

/// <summary>Lists installed programs by the size their installers wrote down, biggest first. Needs no scan.</summary>
public sealed partial class ProgramsPanel : AnalyzerPanelBase
{
    private readonly Func<IReadOnlyList<InstalledProgram>> _read;
    private Dictionary<ItemRow, string> _folders = [];

    [ObservableProperty] private IReadOnlyList<ItemRow> _rows = [];
    [ObservableProperty] private ItemRow? _selectedRow;

    internal ProgramsPanel(AnalyzerContext context, Func<IReadOnlyList<InstalledProgram>> read) : base(context, "Programs")
    {
        _read = read;
        Loading = RefreshAsync();
    }

    public string Note => "Sizes are what each installer reported, so some are missing or wrong. Store apps are not listed. Remove programs from Settings, Apps.";

    // When the scan covers the program's folder, picking the row points at it in the tree.
    partial void OnSelectedRowChanged(ItemRow? value) =>
        Context.Select(value is not null && _folders.TryGetValue(value, out var folder) ? Find(Context.ScanRoot, folder) : null);

    private static DiskNode? Find(DiskNode? scanRoot, string folder)
    {
        var wanted = folder.TrimEnd('\\');
        var node = scanRoot;
        while (node is not null)
        {
            var path = node.FullPath.TrimEnd('\\');
            if (path.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return node;
            if (!wanted.StartsWith(path + @"\", StringComparison.OrdinalIgnoreCase)) return null;

            node = node.Children.FirstOrDefault(child => child.IsDirectory
                && (wanted + @"\").StartsWith(child.FullPath.TrimEnd('\\') + @"\", StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    private Task RefreshAsync() => ComputeAsync(_ => _read().Where(program => !program.IsSystemComponent)
        .OrderByDescending(program => program.EstimatedBytes ?? -1)
        .ThenBy(program => program.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList(), programs =>
    {
        var folders = new Dictionary<ItemRow, string>(ReferenceEqualityComparer.Instance);
        Rows = programs.Select(program =>
        {
            var row = new ItemRow(null, program.Name,
                program.EstimatedBytes is { } bytes ? Analyzer.SizeText.Describe(bytes) : "Size not given",
                string.Join(", ", new[] { program.Publisher, program.Version }.Where(part => !string.IsNullOrWhiteSpace(part))));
            if (program.InstallFolder is { } folder) folders[row] = folder;
            return row;
        }).ToList();
        _folders = folders;

        var unsized = programs.Count(program => program.EstimatedBytes is null);
        SummaryText = $"{ItemRow.Counted(programs.Count, "program", "programs")}, {Analyzer.SizeText.Describe(programs.Sum(program => program.EstimatedBytes ?? 0))} reported in all."
            + (unsized == 0 ? string.Empty : $" {unsized:N0} gave no size.");
        LogLine($"Read {programs.Count:N0} installed programs from Windows' list.");
    });
}
