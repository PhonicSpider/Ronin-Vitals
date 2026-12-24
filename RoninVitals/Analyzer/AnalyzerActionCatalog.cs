namespace RoninVitals.Analyzer;

/// <summary>Every icon button the Analyzer offers, in the order they appear. The icons come from AnalyzerIcons.</summary>
public static class AnalyzerActionCatalog
{
    public const string CopyPath = "copy-path";
    public const string ShowInExplorer = "show-in-explorer";
    public const string SortByName = "sort-by-name";
    public const string EmptyFolders = "empty-folders";
    public const string CollapseAll = "collapse-all";
    public const string ShowDuplicates = "show-duplicates";
    public const string Treemap = "treemap";

    public static IReadOnlyList<AnalyzerAction> All { get; } =
    [
        new(CopyPath, "Copy path", "Copies the full path of the picked file or folder.",
            AnalyzerIcons.Copy, AnalyzerActionNeeds.Selection),
        new(ShowInExplorer, "Show in Explorer", "Opens Windows Explorer with the picked file or folder selected.",
            AnalyzerIcons.OpenFolder, AnalyzerActionNeeds.Selection),
        new(SortByName, "Sort by name", "Sorts the tree by name, folders first, instead of by size.",
            AnalyzerIcons.Sort, AnalyzerActionNeeds.Scan, IsToggle: true),
        new(EmptyFolders, "Empty folders", "Shows only the empty folders, and the folders that hold them.",
            AnalyzerIcons.EmptyFolder, AnalyzerActionNeeds.Scan, IsToggle: true),
        new(CollapseAll, "Collapse all", "Closes every open folder in the results.",
            AnalyzerIcons.Collapse, AnalyzerActionNeeds.Scan),
        new(ShowDuplicates, "Show duplicates", "Opens the Duplicates tab to look for files with the same contents.",
            AnalyzerIcons.Duplicate, AnalyzerActionNeeds.Scan, OpensToolId: "duplicates"),
        new(Treemap, "Treemap", "Shows the results as boxes sized by space, instead of a tree. Open a folder's box to look inside.",
            AnalyzerIcons.Treemap, AnalyzerActionNeeds.Scan, IsToggle: true),
    ];
}
