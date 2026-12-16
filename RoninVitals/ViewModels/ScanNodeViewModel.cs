using CommunityToolkit.Mvvm.ComponentModel;
using RoninVitals.Analyzer;

namespace RoninVitals.ViewModels;

/// <summary>One row in the scan tree. Children are built the first time they are read, so a huge tree costs nothing until it is opened.</summary>
public sealed partial class ScanNodeViewModel : ObservableObject
{
    private readonly DiskNode _node;
    private readonly long _parentBytes;
    private readonly ScanTreeOptions _options;
    private IReadOnlyList<ScanNodeViewModel>? _children;

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isSelected;

    public ScanNodeViewModel(DiskNode node, long parentBytes, ScanTreeOptions? options = null)
    {
        _node = node;
        _parentBytes = parentBytes;
        _options = options ?? new ScanTreeOptions();
    }

    public DiskNode Node => _node;
    public string Name => _node.Name;
    public bool IsDirectory => _node.IsDirectory;
    public long SizeBytes => _node.SizeBytes;
    public string SizeText => Analyzer.SizeText.Describe(_node.SizeBytes);

    /// <summary>The share of the parent folder this row takes, from 0 to 1. Zero when there is no parent size to compare with.</summary>
    public double ShareFraction => _parentBytes > 0 ? Math.Min(1, (double)_node.SizeBytes / _parentBytes) : 0;

    public string ShareText => _parentBytes > 0 ? DescribeShare() : string.Empty;

    public IReadOnlyList<ScanNodeViewModel> Children => _children ??= ArrangeChildren()
        .Select(child => new ScanNodeViewModel(child, _node.SizeBytes, _options))
        .ToList();

    /// <summary>The children that have been built so far, without building any more.</summary>
    internal IEnumerable<ScanNodeViewModel> BuiltChildren => _children ?? [];

    partial void OnIsSelectedChanged(bool value) => _options.SelectionChanged?.Invoke(this, value);

    /// <summary>Closes every folder below this row that has been opened. Rows never opened are left unbuilt.</summary>
    public void CollapseDescendants()
    {
        var pending = new Stack<ScanNodeViewModel>(BuiltChildren);
        while (pending.Count > 0)
        {
            var row = pending.Pop();
            row.IsExpanded = false;
            foreach (var child in row.BuiltChildren) pending.Push(child);
        }
    }

    /// <summary>The whole row as one phrase, for a screen reader: "Downloads, folder, 8.1 GB, 12 percent of its parent".</summary>
    public string AutomationName
    {
        get
        {
            var phrase = $"{Name}, {(IsDirectory ? "folder" : "file")}, {SizeText}";
            return _parentBytes > 0 ? $"{phrase}, {DescribeShare()} of its parent" : phrase;
        }
    }

    public override string ToString() => AutomationName;

    private IEnumerable<DiskNode> ArrangeChildren()
    {
        var visible = _options.VisibleNodes is { } kept ? _node.Children.Where(kept.Contains) : _node.Children;
        return _options.Sort == ScanSortOrder.Name
            ? visible.OrderByDescending(child => child.IsDirectory).ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase)
            : visible.OrderByDescending(child => child.SizeBytes).ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase);
    }

    private string DescribeShare()
    {
        var percent = Math.Round(ShareFraction * 100, MidpointRounding.AwayFromZero);
        return percent < 1 ? "under 1 percent" : $"{percent:0} percent";
    }
}
