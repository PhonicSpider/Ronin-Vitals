using RoninVitals.Analyzer;

namespace RoninVitals.ViewModels;

public enum ScanSortOrder { Size, Name }

/// <summary>
/// How the results tree is arranged, shared by every row so one change rebuilds the whole tree the same way.
/// </summary>
/// <param name="Sort">Biggest first, or folders first and then by name.</param>
/// <param name="VisibleNodes">When set, only these files and folders are listed. Null lists everything.</param>
/// <param name="SelectionChanged">Called with a row and whether it is now selected, so the screen knows what is picked.</param>
public sealed record ScanTreeOptions(
    ScanSortOrder Sort = ScanSortOrder.Size,
    IReadOnlySet<DiskNode>? VisibleNodes = null,
    Action<ScanNodeViewModel, bool>? SelectionChanged = null);
