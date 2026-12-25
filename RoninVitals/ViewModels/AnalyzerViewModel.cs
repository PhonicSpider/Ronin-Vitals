using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Analyzer;
using RoninVitals.Models;
using RoninVitals.Modules;
using RoninVitals.Services;
using RoninVitals.Services.Admin;

namespace RoninVitals.ViewModels;

public enum AnalyzerState { Idle, Scanning, Done, Cancelled, Failed }

/// <summary>
/// The Analyzer screen: pick a drive or folder, scan it, look at the result. Read-only. Leaving the screen cancels a scan in
/// progress without asking, because a scan only reads and nothing is lost by stopping it.
/// </summary>
public sealed partial class AnalyzerViewModel : ObservableObject, ICanLeave
{
    private readonly Action _navigateHome;
    private readonly IAnalyzerScanner _scanner;
    private readonly IAnalyzerScanner _fastScanner;
    private readonly Action<string> _copyText;
    private readonly Func<string?, Task<AnalyzerPathResult>> _resolvePath;
    private readonly string? _downloadsFolder;
    private bool _isCheckingPath;
    private CancellationTokenSource? _scanCancellation;
    private int _currentRun;

    public AnalyzerViewModel(Action navigateHome)
        // While the app runs as administrator the fast scan needs no extra permission, so Scan uses it wherever it works.
        : this(navigateHome, new AnalyzerScanner(useFastScan: ElevationService.IsElevated), () => DriveChoiceRules.Choose(DriveInfo.GetDrives()), FindUserFolders, CopyToClipboard, OnTheWindowThread,
            fastScanner: new AnalyzerScanner(useFastScan: true))
    {
    }

    internal AnalyzerViewModel(
        Action navigateHome,
        IAnalyzerScanner scanner,
        Func<IReadOnlyList<DriveChoice>> listDrives,
        Func<UserFolderShortcuts?> listUserFolders,
        Action<string> copyText,
        Action<Action>? runOnWindowThread = null,
        IReadOnlyList<AnalyzerTool>? tools = null,
        Func<string?, Task<AnalyzerPathResult>>? resolvePath = null,
        Action<string>? revealInExplorer = null,
        Func<DiskNode, IReadOnlySet<DiskNode>>? findEmptyFolders = null,
        IAnalyzerScanner? fastScanner = null)
    {
        _fastScanner = fastScanner ?? scanner;
        _findEmptyFolders = findEmptyFolders ?? EmptyFolderFilter.Build;
        _navigateHome = navigateHome;
        _scanner = scanner;
        _copyText = copyText;
        _resolvePath = resolvePath ?? (text => ResolveInBackground(text, AnalyzerPathRules.Resolve));
        _revealInExplorer = revealInExplorer ?? RevealInExplorer;
        Log = new ActivityLog(runOnWindowThread);
        var userFolders = listUserFolders();
        _downloadsFolder = userFolders?.Downloads;
        Choices = BuildChoices(listDrives(), userFolders);
        ToolItems = (tools ?? AnalyzerToolCatalog.All).Select(tool => new AnalyzerToolItem(tool, isAvailable: !tool.NeedsScan)).ToList();
        Treemap = new TreemapViewModel(SelectNode);
        ActionItems = BuildActionItems();
        RefreshActionAvailability();
    }

    public ActivityLog Log { get; }

    /// <summary>A separate Fast scan button is only for a copy running without administrator rights.</summary>
    public bool ShowFastScan => AdminSplit.IsOn && !ElevationService.IsElevated;

    /// <summary>The boxes shown in place of the tree while the Treemap button is on.</summary>
    public TreemapViewModel Treemap { get; }

    [ObservableProperty] private bool _isTreemapShown;

    /// <summary>The drives and the signed-in person's folders offered in the drop-down.</summary>
    public IReadOnlyList<PathChoice> Choices { get; }

    [ObservableProperty] private AnalyzerState _state = AnalyzerState.Idle;
    [ObservableProperty] private string _targetText = string.Empty;
    [ObservableProperty] private string? _pathProblem;
    [ObservableProperty] private string _stateMessage = string.Empty;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private ScanNodeViewModel? _root;
    [ObservableProperty] private bool _isLogHidden;

    [ObservableProperty] private AnalyzerTool? _selectedTool;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasToolPanel))]
    private object? _toolPanel;

    [ObservableProperty] private string? _toolMessage;

    /// <summary>The tab that is picked. Picking one opens its tool; the screen's tab strip is bound to this both ways.</summary>
    [ObservableProperty] private AnalyzerToolItem? _selectedToolItem;
    private bool _isSyncingTab;

    private AnalyzerTool? _hoveredTool;
    private CancellationTokenSource? _toolCancellation;
    private ScanNodeViewModel? _selectedRow;

    public IReadOnlyList<AnalyzerToolItem> ToolItems { get; }
    public bool HasTools => ToolItems.Count > 0;
    public bool HasToolPanel => ToolPanel is not null;

    public string ToolPlaceholderText => !HasTools
        ? "Tools will show their options here."
        : CanUseScanTools ? "Pick a tab above to see its options here." : "Scan a drive or a folder first. Most of the tabs above open once a scan has finished.";

    /// <summary>Shown in the caption until there is a scan, because a button that can't be used yet can't be pointed at or tabbed to.</summary>
    public const string NoScanHint = "Most of the tools and buttons below open once a scan has finished.";

    /// <summary>
    /// The one-line caption under the buttons: the action or tab pointed at, else a hint before there is a scan, else nothing.
    /// An open tab already shows its own description.
    /// </summary>
    public string CaptionText => (_hoveredAction?.Description ?? _hoveredTool?.Description) ?? (CanUseScanTools ? string.Empty : NoScanHint);

    public bool IsScanning => State == AnalyzerState.Scanning;
    public bool HasPathProblem => PathProblem is not null;
    public bool HasToolMessage => !string.IsNullOrEmpty(ToolMessage);
    public bool HasStateMessage => !string.IsNullOrEmpty(StateMessage);

    /// <summary>The single top row of the tree, as a list because a tree control needs one.</summary>
    public IReadOnlyList<ScanNodeViewModel> Roots => Root is null ? [] : [Root];

    public bool HasResult => Root is not null;

    public string LogToggleText => IsLogHidden ? "Show" : "Hide";

    private bool CanUseScanTools => Root is not null && State != AnalyzerState.Scanning;

    partial void OnStateChanged(AnalyzerState value)
    {
        OnPropertyChanged(nameof(IsScanning));
        OnPropertyChanged(nameof(CaptionText));
        OnPropertyChanged(nameof(ToolPlaceholderText));
        RefreshToolAvailability();
        RefreshActionAvailability();
    }

    partial void OnPathProblemChanged(string? value) => OnPropertyChanged(nameof(HasPathProblem));

    partial void OnToolMessageChanged(string? value) => OnPropertyChanged(nameof(HasToolMessage));

    partial void OnSelectedToolItemChanged(AnalyzerToolItem? value)
    {
        if (_isSyncingTab || value is null) return;

        SelectTool(value.Tool);
        // A tab that could not open goes back to the one that is open, so the strip never shows a tab with no panel.
        ShowTabForOpenTool();
    }

    partial void OnStateMessageChanged(string value) => OnPropertyChanged(nameof(HasStateMessage));

    partial void OnRootChanged(ScanNodeViewModel? value)
    {
        OnPropertyChanged(nameof(Roots));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(CaptionText));
        OnPropertyChanged(nameof(ToolPlaceholderText));
        RefreshToolAvailability();
        RefreshActionAvailability();
    }

    partial void OnIsLogHiddenChanged(bool value) => OnPropertyChanged(nameof(LogToggleText));

    /// <summary>Stays enabled while it works, so keyboard focus is not thrown out of the button. A second press does nothing.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Scan() => ScanWith(_scanner);

    /// <summary>Reads the drive's file table, which needs administrator rights. Declining the prompt gives the ordinary scan.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task FastScan() => ScanWith(_fastScanner);

    private async Task ScanWith(IAnalyzerScanner scanner)
    {
        if (State == AnalyzerState.Scanning || _isCheckingPath) return;

        // Checking whether a path exists can wait on a sleeping network share, so it is done off the window thread.
        AnalyzerPathResult resolved;
        _isCheckingPath = true;
        try
        {
            resolved = await _resolvePath(TargetText);
        }
        finally
        {
            _isCheckingPath = false;
        }

        // Cleared first so the same problem twice is still a change, and a screen reader says it again.
        PathProblem = null;
        PathProblem = resolved.Problem;
        if (resolved.Target is not { } target) return;

        if (target.Kind == AnalyzerTargetKind.File)
        {
            StateMessage = DescribeFile(target.FullPath);
            return;
        }

        await RunScanAsync(target, scanner);
    }

    internal static Task<AnalyzerPathResult> ResolveInBackground(string? text, Func<string?, AnalyzerPathResult> resolve) => Task.Run(() => resolve(text));

    /// <summary>A file can't be scanned, so say how big it is and ask for a folder. The file may have gone since the path was checked.</summary>
    internal static string DescribeFile(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            return $"{name} is a file ({SizeText.Describe(new FileInfo(path).Length)}). Pick a drive or a folder to scan.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"{name} can't be read. Pick a drive or a folder to scan.";
        }
    }

    private async Task RunScanAsync(AnalyzerTarget target, IAnalyzerScanner scanner)
    {
        var run = ++_currentRun;
        _scanCancellation = new CancellationTokenSource();
        var cancellationToken = _scanCancellation.Token;
        var progress = new Progress<ScanProgress>(report =>
        {
            if (run == _currentRun) ProgressText = $"{report.ItemsCounted:N0} items found so far";
        });

        if (SelectedTool is { NeedsScan: true }) CloseTool();
        ToolMessage = null;
        State = AnalyzerState.Scanning;
        StateMessage = $"Scanning {target.FullPath}.";
        ProgressText = "Starting";
        Log.Clear();
        Write($"Scanning {target.FullPath}");

        try
        {
            // A cancelled scan may still be winding down when the next one starts; it no longer has the log.
            var outcome = await scanner.ScanAsync(target, line => { if (run == _currentRun) Write(line); }, progress, cancellationToken);
            if (run != _currentRun) return;

            ResetViewChoices();
            Root = BuildRoot(outcome.Root);
            Write($"Finished with the {outcome.EngineName} in {outcome.Elapsed.TotalSeconds:F1} s");
            State = AnalyzerState.Done;
            StateMessage = $"Scanned {target.FullPath} in {DescribeElapsed(outcome.Elapsed)}. {outcome.ItemCount:N0} items.";
        }
        catch (OperationCanceledException)
        {
            // Cancel already set the state. A scan that was cancelled and replaced has nothing left to report.
        }
        catch (Exception exception)
        {
            if (run != _currentRun) return;

            Write($"The scan failed: {exception.Message}");
            State = AnalyzerState.Failed;
            StateMessage = Root is null
                ? "The scan could not finish. The activity log below has the reason."
                : "The scan could not finish. The earlier result is still shown, and the activity log below has the reason.";
        }
        finally
        {
            if (run == _currentRun) ProgressText = string.Empty;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (State != AnalyzerState.Scanning) return;

        _scanCancellation?.Cancel();
        _currentRun++;
        Write("Scan cancelled");
        ProgressText = string.Empty;
        State = AnalyzerState.Cancelled;
        StateMessage = Root is null ? "Scan cancelled." : "Scan cancelled. The earlier result is still shown.";
    }

    [RelayCommand]
    private void Back() => _navigateHome();

    [RelayCommand]
    private void CopyLog() => _copyText(string.Join('\n', Log.Lines.Select(line => line.Text)));

    [RelayCommand]
    private void ToggleLog() => IsLogHidden = !IsLogHidden;

    [RelayCommand]
    private void SelectTool(AnalyzerTool? tool)
    {
        if (tool is null) return;

        if (tool.NeedsScan && !CanUseScanTools)
        {
            ToolMessage = null;
            ToolMessage = $"{tool.Title} needs a finished scan first. Scan a drive or a folder, then pick it again.";
            return;
        }

        // Picking the tool that is already open leaves it alone, so a running or finished search is not thrown away.
        if (tool == SelectedTool && ToolPanel is not null)
        {
            ToolMessage = null;
            ShowTabForOpenTool();
            return;
        }

        CloseTool();
        ToolMessage = null;
        var cancellation = new CancellationTokenSource();
        try
        {
            ToolPanel = tool.CreatePanel(new AnalyzerContext(Root?.Node, SelectNode, Log, cancellation.Token) { DownloadsFolder = _downloadsFolder });
        }
        catch (Exception exception)
        {
            cancellation.Cancel();
            cancellation.Dispose();
            Write($"{tool.Title} could not open: {exception.Message}");
            ToolMessage = $"{tool.Title} could not open. The activity log has the reason.";
            return;
        }

        _toolCancellation = cancellation;
        SelectedTool = tool;
        MarkSelectedToolItem();
        ShowTabForOpenTool();
    }

    /// <summary>Called as the pointer or keyboard focus moves over a tool, so the caption can describe it. Null when it moves off.</summary>
    public void HoverTool(AnalyzerTool? tool)
    {
        _hoveredTool = tool;
        OnPropertyChanged(nameof(CaptionText));
    }

    private void CloseTool()
    {
        _toolCancellation?.Cancel();
        _toolCancellation?.Dispose();
        _toolCancellation = null;
        ToolPanel = null;
        SelectedTool = null;
        MarkSelectedToolItem();
        ShowTabForOpenTool();
    }

    /// <summary>Points the tab strip at the open tool, or at no tab when none is open, without opening anything.</summary>
    private void ShowTabForOpenTool()
    {
        _isSyncingTab = true;
        try
        {
            SelectedToolItem = ToolItems.FirstOrDefault(item => item.Tool == SelectedTool);
        }
        finally
        {
            _isSyncingTab = false;
        }
    }

    private void MarkSelectedToolItem()
    {
        foreach (var item in ToolItems) item.IsSelected = item.Tool == SelectedTool;
    }

    private void RefreshToolAvailability()
    {
        foreach (var item in ToolItems) item.IsAvailable = !item.Tool.NeedsScan || CanUseScanTools;
    }

    /// <summary>
    /// Selects a file or folder in the tree and opens the folders above it. Null clears the pick. A node that is not in this tree changes
    /// nothing, and one that the Empty folders view hides says so and leaves the current pick where it is.
    /// </summary>
    private void SelectNode(DiskNode? target)
    {
        if (target is null)
        {
            if (_selectedRow is not null) _selectedRow.IsSelected = false;
            return;
        }

        if (Root is null) return;

        var pathFromRoot = new Stack<DiskNode>();
        for (var node = target; node is not null; node = node.Parent) pathFromRoot.Push(node);
        if (pathFromRoot.Pop() != Root.Node) return;

        var row = Root;
        while (pathFromRoot.Count > 0)
        {
            var next = row.Children.FirstOrDefault(child => child.Node == pathFromRoot.Peek());
            if (next is null)
            {
                if (_visibleNodes is not null)
                {
                    ToolMessage = null;
                    ToolMessage = "That item is hidden while only empty folders are showing. Turn Empty folders off to see it.";
                }

                return;
            }

            row.IsExpanded = true;
            pathFromRoot.Pop();
            row = next;
        }

        if (_selectedRow is not null) _selectedRow.IsSelected = false;
        row.IsSelected = true;
    }

    public Task<bool> CanLeaveAsync()
    {
        Cancel();
        CloseTool();
        return Task.FromResult(true);
    }

    private void Write(string text) => Log.Write(ConsoleLineKind.Output, text);

    private static string DescribeElapsed(TimeSpan elapsed) => elapsed.TotalSeconds switch
    {
        < 1 => "under a second",
        < 2 => "1 second",
        < 90 => $"{Math.Round(elapsed.TotalSeconds):0} seconds",
        _ => $"{elapsed.TotalMinutes:0.#} minutes",
    };

    private static List<PathChoice> BuildChoices(IReadOnlyList<DriveChoice> drives, UserFolderShortcuts? folders)
    {
        var choices = drives.Select(drive => new PathChoice(drive.Root, drive.ToString())).ToList();
        if (folders is null) return choices;

        choices.Add(new PathChoice(folders.Downloads, $"Downloads ({folders.Downloads})"));
        choices.Add(new PathChoice(folders.Desktop, $"Desktop ({folders.Desktop})"));
        choices.Add(new PathChoice(folders.Documents, $"Documents ({folders.Documents})"));
        return choices;
    }

    // Resolves through the signed-in person, so an administrator who approved the prompt for someone else sees that person's folders.
    private static UserFolderShortcuts? FindUserFolders()
    {
        using var locations = UserLocations.Resolve();
        return locations is null ? null : new UserFolderShortcuts(locations.Downloads, locations.Desktop, locations.Documents);
    }

    private static void CopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (COMException)
        {
            // The clipboard can be held by another program for a moment. Copying again works.
        }
    }

    private static void OnTheWindowThread(Action change)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) change();
        else dispatcher.BeginInvoke(change);
    }
}
