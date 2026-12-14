using CommunityToolkit.Mvvm.ComponentModel;
using RoninVitals.Analyzer;

namespace RoninVitals.ViewModels;

/// <summary>One row in the scan tree. Children are built the first time they are read, so a huge tree costs nothing until it is opened.</summary>
public sealed partial class ScanNodeViewModel : ObservableObject
{
    private readonly DiskNode _node;
    private readonly long _parentBytes;
    private IReadOnlyList<ScanNodeViewModel>? _children;

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isSelected;

    public ScanNodeViewModel(DiskNode node, long parentBytes)
    {
        _node = node;
        _parentBytes = parentBytes;
    }

    public DiskNode Node => _node;
    public string Name => _node.Name;
    public bool IsDirectory => _node.IsDirectory;
    public long SizeBytes => _node.SizeBytes;
    public string SizeText => Analyzer.SizeText.Describe(_node.SizeBytes);
    public bool HasChildren => _node.Children.Count > 0;

    /// <summary>The share of the parent folder this row takes, from 0 to 1. Zero when there is no parent size to compare with.</summary>
    public double ShareFraction => _parentBytes > 0 ? Math.Min(1, (double)_node.SizeBytes / _parentBytes) : 0;

    public string ShareText => _parentBytes > 0 ? DescribeShare() : string.Empty;

    public IReadOnlyList<ScanNodeViewModel> Children => _children ??= _node.Children
        .OrderByDescending(child => child.SizeBytes)
        .ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase)
        .Select(child => new ScanNodeViewModel(child, _node.SizeBytes))
        .ToList();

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

    private string DescribeShare()
    {
        var percent = Math.Round(ShareFraction * 100, MidpointRounding.AwayFromZero);
        return percent < 1 ? "under 1 percent" : $"{percent:0} percent";
    }
}
