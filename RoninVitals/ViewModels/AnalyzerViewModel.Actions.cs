using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using RoninVitals.Analyzer;
using RoninVitals.Models;

namespace RoninVitals.ViewModels;

/// <summary>The icon buttons under the path box, and how the results tree is arranged when a toggle is on.</summary>
public sealed partial class AnalyzerViewModel
{
    private const int FoldersOpenedForEmptyFolderView = 300;

    private readonly Action<string> _revealInExplorer;
    private readonly Func<DiskNode, IReadOnlySet<DiskNode>> _findEmptyFolders;
    private HashSet<DiskNode> _openFolders = [];
    private bool _treeIsFiltered;
    private ScanSortOrder _sortOrder = ScanSortOrder.Size;
    private IReadOnlySet<DiskNode>? _visibleNodes;
    private AnalyzerAction? _hoveredAction;

    public IReadOnlyList<AnalyzerActionItem> ActionItems { get; private set; } = [];
    public bool HasActions => ActionItems.Count > 0;

    /// <summary>The file or folder picked in the results tree, or null when nothing is.</summary>
    public DiskNode? SelectedNode => _selectedRow?.Node;

    /// <summary>Called as the pointer or keyboard focus moves over an action button, so the caption can describe it. Null when it moves off.</summary>
    public void HoverAction(AnalyzerAction? action)
    {
        _hoveredAction = action;
        OnPropertyChanged(nameof(CaptionText));
    }

    private List<AnalyzerActionItem> BuildActionItems() => AnalyzerActionCatalog.All.Select(action => action.Id switch
    {
        AnalyzerActionCatalog.CopyPath => new AnalyzerActionItem(action, CopySelectedPath),
        AnalyzerActionCatalog.ShowInExplorer => new AnalyzerActionItem(action, ShowSelectedInExplorer),
        AnalyzerActionCatalog.SortByName => new AnalyzerActionItem(action, () => { }, SortByNameAsync),
        AnalyzerActionCatalog.EmptyFolders => new AnalyzerActionItem(action, () => { }, ShowOnlyEmptyFoldersAsync),
        AnalyzerActionCatalog.CollapseAll => new AnalyzerActionItem(action, CollapseAll),
        AnalyzerActionCatalog.Treemap => new AnalyzerActionItem(action, () => { }, ShowTreemapAsync),
        _ => new AnalyzerActionItem(action, () => OpenToolFor(action)),
    }).ToList();

    private void RefreshActionAvailability()
    {
        foreach (var item in ActionItems)
        {
            var needsPickedRow = item.Action.Needs == AnalyzerActionNeeds.Selection;
            var toolExists = item.Action.OpensToolId is null || FindToolItem(item.Action.OpensToolId) is not null;
            item.IsAvailable = CanUseScanTools && toolExists && (!needsPickedRow || _selectedRow is not null);
            item.RunCommand.NotifyCanExecuteChanged();
        }
    }

    private AnalyzerToolItem? FindToolItem(string toolId) => ToolItems.FirstOrDefault(item => string.Equals(item.Tool.Id, toolId, StringComparison.OrdinalIgnoreCase));

    private void OpenToolFor(AnalyzerAction action)
    {
        if (action.OpensToolId is not { } toolId || FindToolItem(toolId) is not { } item) return;

        Write($"[{action.Title}] Opening the {item.Title} tab.");
        SelectTool(item.Tool);
    }

    private Task ShowTreemapAsync(bool on)
    {
        IsTreemapShown = on;
        if (on && Root?.Node is { } rootNode) Treemap.Show(rootNode);
        Write(on ? "[Treemap] Showing the results as boxes sized by space." : "[Treemap] Showing the tree again.");
        return Task.CompletedTask;
    }

    private void CollapseAll()
    {
        Root?.CollapseDescendants();
        Write("[Collapse all] Closed every open folder.");
    }

    private void CopySelectedPath()
    {
        if (SelectedNode is not { } node) return;

        _copyText(node.FullPath);
        Write($"[Copy path] Copied {node.FullPath}");
    }

    private void ShowSelectedInExplorer()
    {
        if (SelectedNode is not { } node) return;

        if (!File.Exists(node.FullPath) && !Directory.Exists(node.FullPath))
        {
            ToolMessage = null;
            ToolMessage = "That file or folder is no longer there.";
            return;
        }

        Log.Write(ConsoleLineKind.Command, $"\"{ExplorerPath}\" {ExplorerArguments(node.FullPath)}");
        try
        {
            _revealInExplorer(node.FullPath);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            Write($"[Show in Explorer] Could not open Explorer: {exception.Message}");
            ToolMessage = "Windows Explorer could not be opened. The activity log has the reason.";
        }
    }

    /// <summary>The full path to Explorer. A bare name would be looked for in the app's own folder first, and this app runs as administrator.</summary>
    internal static string ExplorerPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <summary>Asks Explorer to select the item in its folder. A whole drive has no folder around it, so it is just opened.</summary>
    internal static string ExplorerArguments(string path) =>
        Path.GetPathRoot(path) == path ? path : $"/select,\"{path}\"";

    private static void RevealInExplorer(string path) =>
        Process.Start(new ProcessStartInfo(ExplorerPath) { Arguments = ExplorerArguments(path), UseShellExecute = false })?.Dispose();

    private Task SortByNameAsync(bool byName)
    {
        _sortOrder = byName ? ScanSortOrder.Name : ScanSortOrder.Size;
        RebuildTree();
        Write(byName ? "[Sort by name] The tree is sorted by name, folders first." : "[Sort by name] The tree is sorted by size again.");
        return Task.CompletedTask;
    }

    private async Task ShowOnlyEmptyFoldersAsync(bool on)
    {
        ToolMessage = null;
        if (!on)
        {
            _visibleNodes = null;
            RebuildTree();
            Write("[Empty folders] Showing every file and folder again.");
            return;
        }

        if (Root?.Node is not { } rootNode) return;

        // Looking through the whole scan can take a moment on a big drive, so it is done off the window thread.
        var run = _currentRun;
        var toggle = ActionItems.Single(item => item.Action.Id == AnalyzerActionCatalog.EmptyFolders);
        var kept = await Task.Run(() => _findEmptyFolders(rootNode));

        // Switched off while it was looking: the person has already moved on.
        if (!toggle.IsChecked) return;

        // A different scan replaced this one, so the answer no longer fits what is on screen.
        if (run != _currentRun || Root?.Node != rootNode)
        {
            toggle.ResetToOff();
            return;
        }

        if (kept.Count == 0)
        {
            ToolMessage = "No empty folders in this scan.";
            toggle.ResetToOff();
            return;
        }

        _visibleNodes = kept;
        RebuildTree();
        Write("[Empty folders] Showing the empty folders and the folders above them.");
    }

    private ScanNodeViewModel BuildRoot(DiskNode rootNode)
    {
        _treeIsFiltered = _visibleNodes is not null;
        return new ScanNodeViewModel(rootNode, parentBytes: 0, new ScanTreeOptions(_sortOrder, _visibleNodes, OnRowSelectionChanged));
    }

    /// <summary>
    /// Builds the tree again with the current sort and filter, then picks the same row again if it is still shown. The folders the person
    /// had open are opened again; the Empty folders view opens its own, and the person's are remembered for when it is switched off.
    /// </summary>
    private void RebuildTree()
    {
        if (Root?.Node is not { } rootNode) return;

        var pickedNode = SelectedNode;
        if (!_treeIsFiltered) _openFolders = CollectOpenFolders(Root);
        _selectedRow = null;
        Root = BuildRoot(rootNode);
        if (_visibleNodes is not null)
        {
            Root.IsExpanded = true;
            OpenFoldersAboveEmptyOnes(Root);
        }
        else
        {
            ReopenFolders(Root, _openFolders);
        }

        SelectNode(pickedNode);
        RefreshActionAvailability();
        OnPropertyChanged(nameof(SelectedNode));
    }

    /// <summary>The folders that are open now. Only rows that were ever opened have children built, so rows never opened cost nothing.</summary>
    private static HashSet<DiskNode> CollectOpenFolders(ScanNodeViewModel root)
    {
        var open = new HashSet<DiskNode>();
        var pending = new Stack<ScanNodeViewModel>([root]);
        while (pending.Count > 0)
        {
            var row = pending.Pop();
            if (row.IsExpanded) open.Add(row.Node);
            foreach (var child in row.BuiltChildren) pending.Push(child);
        }

        return open;
    }

    /// <summary>Opens the rows for the given folders. It only builds the rows on the way down to them, so the rest of the tree stays unbuilt.</summary>
    private static void ReopenFolders(ScanNodeViewModel root, HashSet<DiskNode> folders)
    {
        var onTheWay = new HashSet<DiskNode>(folders);
        foreach (var folder in folders)
        {
            for (var above = folder.Parent; above is not null && onTheWay.Add(above); above = above.Parent)
            {
            }
        }

        var pending = new Stack<ScanNodeViewModel>([root]);
        while (pending.Count > 0)
        {
            var row = pending.Pop();
            if (!onTheWay.Contains(row.Node)) continue;

            if (folders.Contains(row.Node)) row.IsExpanded = true;
            foreach (var child in row.Children.Where(child => child.IsDirectory)) pending.Push(child);
        }
    }

    /// <summary>Opens the folders from the top down, a limited number, so the empty folders can be seen without opening every one.</summary>
    private static void OpenFoldersAboveEmptyOnes(ScanNodeViewModel root)
    {
        var pending = new Queue<ScanNodeViewModel>([root]);
        for (var opened = 0; pending.Count > 0 && opened < FoldersOpenedForEmptyFolderView;)
        {
            var row = pending.Dequeue();
            var children = row.Children;
            if (children.Count == 0) continue;

            row.IsExpanded = true;
            opened++;
            foreach (var child in children.Where(child => child.IsDirectory)) pending.Enqueue(child);
        }
    }

    /// <summary>A new scan starts from the plain view: sorted by size, nothing filtered, nothing picked.</summary>
    private void ResetViewChoices()
    {
        _sortOrder = ScanSortOrder.Size;
        _visibleNodes = null;
        _treeIsFiltered = false;
        _openFolders = [];
        _selectedRow = null;
        IsTreemapShown = false;
        Treemap.Clear();
        foreach (var item in ActionItems.Where(item => item.IsToggle)) item.ResetToOff();
        OnPropertyChanged(nameof(SelectedNode));
    }

    private void OnRowSelectionChanged(ScanNodeViewModel row, bool isSelected)
    {
        if (isSelected) _selectedRow = row;
        else if (ReferenceEquals(_selectedRow, row)) _selectedRow = null;
        else return;

        OnPropertyChanged(nameof(SelectedNode));
        RefreshActionAvailability();
    }
}
