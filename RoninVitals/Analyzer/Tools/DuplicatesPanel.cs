using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RoninVitals.Analyzer.Tools;

/// <summary>A line in the duplicates list: a header naming a group of identical files, or one copy in that group (which has a <see cref="Node"/>).</summary>
public sealed record DuplicateRow(string Text, DiskNode? Node)
{
    public bool IsHeader => Node is null;
    public string AutomationName => IsHeader ? Text : $"Copy at {Text}";
}

/// <summary>Finds files with exactly the same contents. It reads the files, so nothing starts until the person presses Find.</summary>
public sealed partial class DuplicatesPanel : AnalyzerPanelBase
{
    private const int MaxGroupsShown = 200;
    private CancellationTokenSource? _search;

    [ObservableProperty] private IReadOnlyList<DuplicateRow> _rows = [];
    [ObservableProperty] private SizeChoice _selectedMinimumSize;
    [ObservableProperty] private DuplicateRow? _selectedRow;
    [ObservableProperty] private string _progressText = string.Empty;

    public DuplicatesPanel(AnalyzerContext context) : base(context, "Duplicates")
    {
        MinimumSizeChoices =
        [
            new("Any size", 1), new("100 KB or more", 100L * 1024), new("1 MB or more", 1024L * 1024),
            new("10 MB or more", 10L * 1024 * 1024), new("100 MB or more", 100L * 1024 * 1024),
        ];
        _selectedMinimumSize = MinimumSizeChoices[2];
        PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(IsWorking)) OnPropertyChanged(nameof(ActionText));
        };
    }

    public IReadOnlyList<SizeChoice> MinimumSizeChoices { get; }

    /// <summary>The one button reads Find duplicates, then Stop while it works, so keyboard focus stays on it.</summary>
    public string ActionText => IsWorking ? "Stop" : "Find duplicates";

    // Ctrl+click on the picked chip can clear it. A choice is always needed, so the last one is kept.
    partial void OnSelectedMinimumSizeChanged(SizeChoice? oldValue, SizeChoice newValue)
    {
        if (newValue is null) SelectedMinimumSize = oldValue!;
    }

    partial void OnSelectedRowChanged(DuplicateRow? value)
    {
        if (value?.Node is { } node) Context.Select(node);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task FindOrStop()
    {
        if (IsWorking)
        {
            _search?.Cancel();
            return;
        }

        var minimum = SelectedMinimumSize;
        using var search = CancellationTokenSource.CreateLinkedTokenSource(Context.CancellationToken);
        _search = search;
        IsWorking = true;
        SelectedRow = null;
        Rows = [];
        SummaryText = string.Empty;
        LogLine($"Looking for files with the same contents ({minimum.Label}). This reads the files.");
        try
        {
            var progress = new Progress<string>(text => ProgressText = text);
            var groups = await DuplicateFinder.FindDuplicatesAsync(ScanRoot, progress, search.Token, minimum.Bytes);
            Show(groups);
        }
        catch (OperationCanceledException)
        {
            SummaryText = "Stopped before it finished.";
            LogLine("Stopped before it finished.");
        }
        finally
        {
            _search = null;
            ProgressText = string.Empty;
            IsWorking = false;
        }
    }

    private void Show(List<DuplicateFinder.DuplicateGroup> groups)
    {
        var rows = new List<DuplicateRow>();
        foreach (var group in groups.Take(MaxGroupsShown))
        {
            rows.Add(new DuplicateRow($"{group.Count} copies of a {SizeText.Describe(group.SizeBytes)} file, {SizeText.Describe(group.WastedBytes)} could be freed", null));
            rows.AddRange(group.Files.OrderBy(file => file.FullPath, StringComparer.OrdinalIgnoreCase).Select(file => new DuplicateRow(file.FullPath, file)));
        }

        Rows = rows;
        var wastedBytes = groups.Sum(group => group.WastedBytes);
        var groupWord = groups.Count == 1 ? "group" : "groups";
        SummaryText = groups.Count == 0
            ? "No duplicate files found."
            : $"{groups.Count:N0} {groupWord} of identical files, {SizeText.Describe(wastedBytes)} could be freed." +
              (groups.Count > MaxGroupsShown ? $" Showing the {MaxGroupsShown} that waste the most." : string.Empty);
        LogLine(groups.Count == 0 ? "Found no duplicate files." : $"Found {groups.Count:N0} {groupWord}, {SizeText.Describe(wastedBytes)} could be freed.");
    }
}
