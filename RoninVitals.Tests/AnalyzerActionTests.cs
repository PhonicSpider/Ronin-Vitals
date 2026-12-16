using System.IO;
using RoninVitals.Analyzer;
using RoninVitals.Models;
using RoninVitals.ViewModels;

namespace RoninVitals.Tests;

public sealed class AnalyzerActionTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("analyzer-actions");
    private readonly List<string> _copied = [];
    private readonly List<string> _revealed = [];

    public void Dispose() => _folder.Delete(recursive: true);

    private sealed class TreeScanner(Func<AnalyzerTarget, DiskNode> build) : IAnalyzerScanner
    {
        public Task<ScanOutcome> ScanAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
            Task.FromResult(new ScanOutcome(build(target), "Directory walk", TimeSpan.FromSeconds(1), 1));
    }

    /// <summary>Data: Docs (a.txt), an empty folder, Media (movie.mkv and an empty Hollow folder), and z.bin. Real files exist for the ones Explorer is asked about.</summary>
    private DiskNode BuildTree(AnalyzerTarget target)
    {
        string Make(string name) => Path.Combine(target.FullPath, name);
        var root = new DiskNode { Name = "Data", FullPath = target.FullPath, IsDirectory = true };
        DiskNode Add(DiskNode parent, string name, bool isDirectory, long size)
        {
            var node = new DiskNode { Name = name, FullPath = Path.Combine(parent.FullPath, name), IsDirectory = isDirectory, SizeBytes = size, Parent = parent };
            parent.Children.Add(node);
            for (var up = parent; up is not null; up = up.Parent) up.SizeBytes += size;
            return node;
        }

        var docs = Add(root, "Docs", true, 0);
        Add(docs, "a.txt", false, 100);
        Add(root, "Empty", true, 0);
        var media = Add(root, "Media", true, 0);
        Add(media, "movie.mkv", false, 900);
        Add(media, "Hollow", true, 0);
        Add(root, "z.bin", false, 500);
        Directory.CreateDirectory(Make("Docs"));
        File.WriteAllText(Make(@"Docs\a.txt"), "a");
        return root;
    }

    private AnalyzerViewModel Create(params AnalyzerTool[] extraTools)
    {
        var tools = extraTools.Length == 0 ? [new AnalyzerTool("duplicates", "Duplicates", "Finds identical files.", "M0,0 L8,8", NeedsScan: true, _ => new object())] : extraTools;
        return new AnalyzerViewModel(() => { }, new TreeScanner(BuildTree), () => [], () => null, _copied.Add, tools: tools, resolvePath: AnalyzerViewModelTests.ResolveNow, revealInExplorer: _revealed.Add)
        {
            TargetText = _folder.FullName,
        };
    }

    private static AnalyzerActionItem Action(AnalyzerViewModel model, string id) => model.ActionItems.Single(item => item.Action.Id == id);

    private static async Task SetEmptyFolders(AnalyzerViewModel model, bool on)
    {
        var item = Action(model, "empty-folders");
        item.IsChecked = on;
        await item.Completion;
    }

    private static ScanNodeViewModel RowNamed(ScanNodeViewModel parent, string name) => parent.Children.Single(child => child.Name == name);

    [Fact]
    public void BeforeAScanNoActionIsAvailableAndEachSaysWhy()
    {
        var model = Create();

        Assert.True(model.HasActions);
        Assert.All(model.ActionItems, item => Assert.False(item.IsAvailable, item.Action.Id));
        Assert.Contains("Needs a finished scan first", Action(model, "collapse-all").HelpText);
        Assert.Contains("picked", Action(model, "copy-path").HelpText);
    }

    [Fact]
    public async Task AfterAScanTheScanActionsOpenUpButThePathActionsWaitForAPickedRow()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);

        Assert.True(Action(model, "collapse-all").IsAvailable);
        Assert.True(Action(model, "sort-by-name").IsAvailable);
        Assert.False(Action(model, "copy-path").IsAvailable);
        Assert.False(Action(model, "show-in-explorer").IsAvailable);

        RowNamed(model.Root!, "z.bin").IsSelected = true;

        Assert.True(Action(model, "copy-path").IsAvailable);
        Assert.True(Action(model, "show-in-explorer").IsAvailable);

        RowNamed(model.Root!, "z.bin").IsSelected = false;
        Assert.False(Action(model, "copy-path").IsAvailable);
    }

    [Fact]
    public async Task CopyPathCopiesThePickedItemsFullPathAndLogsIt()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        var picked = RowNamed(model.Root!, "z.bin");
        picked.IsSelected = true;

        Action(model, "copy-path").RunCommand.Execute(null);

        Assert.Equal([picked.Node.FullPath], _copied);
        Assert.Contains(model.Log.Lines, line => line.Text.Contains("Copied") && line.Text.Contains("z.bin"));
    }

    [Fact]
    public async Task ShowInExplorerAsksForThePickedItemAndLogsTheExactCommand()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        var docs = RowNamed(model.Root!, "Docs");
        docs.IsExpanded = true;
        var file = docs.Children.Single();
        file.IsSelected = true;

        Action(model, "show-in-explorer").RunCommand.Execute(null);

        Assert.Equal([file.Node.FullPath], _revealed);
        Assert.Contains(model.Log.Lines, line => line.Kind == ConsoleLineKind.Command && line.Text == $"\"{AnalyzerViewModel.ExplorerPath}\" {AnalyzerViewModel.ExplorerArguments(file.Node.FullPath)}");
    }

    [Fact]
    public async Task ShowInExplorerOnSomethingThatIsGoneSaysSoAndOpensNothing()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        RowNamed(model.Root!, "z.bin").IsSelected = true; // the stub never wrote z.bin to disk

        Action(model, "show-in-explorer").RunCommand.Execute(null);

        Assert.Empty(_revealed);
        Assert.Contains("no longer", model.ToolMessage);
    }

    [Fact]
    public async Task SortByNameReordersTheTreeAndKeepsThePickedRowPicked()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        Assert.Equal(["Media", "z.bin", "Docs", "Empty"], model.Root!.Children.Select(child => child.Name));
        RowNamed(model.Root, "z.bin").IsSelected = true;

        Action(model, "sort-by-name").IsChecked = true;

        Assert.Equal(["Docs", "Empty", "Media", "z.bin"], model.Root!.Children.Select(child => child.Name));
        Assert.True(RowNamed(model.Root, "z.bin").IsSelected);
        Assert.Equal("z.bin", model.SelectedNode?.Name);

        Action(model, "sort-by-name").IsChecked = false;
        Assert.Equal(["Media", "z.bin", "Docs", "Empty"], model.Root!.Children.Select(child => child.Name));
    }

    [Fact]
    public async Task TheEmptyFoldersToggleShowsOnlyEmptyFoldersAndTheFoldersAboveThemAndOpensThemUp()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);

        await SetEmptyFolders(model, true);

        Assert.Equal(["Media", "Empty"], model.Root!.Children.Select(child => child.Name));
        var media = RowNamed(model.Root, "Media");
        Assert.True(model.Root.IsExpanded);
        Assert.True(media.IsExpanded);
        Assert.Equal(["Hollow"], media.Children.Select(child => child.Name));

        await SetEmptyFolders(model, false);
        Assert.Equal(4, model.Root!.Children.Count);
    }

    [Fact]
    public async Task WhenNothingIsEmptyTheToggleSaysSoAndTheTreeStillShowsEverything()
    {
        var model = new AnalyzerViewModel(() => { }, new TreeScanner(target =>
        {
            var root = new DiskNode { Name = "Data", FullPath = target.FullPath, IsDirectory = true, SizeBytes = 5 };
            root.Children.Add(new DiskNode { Name = "a.bin", FullPath = target.FullPath + @"\a.bin", SizeBytes = 5, Parent = root });
            return root;
        }), () => [], () => null, _copied.Add, tools: [], resolvePath: AnalyzerViewModelTests.ResolveNow, revealInExplorer: _revealed.Add) { TargetText = _folder.FullName };
        await model.ScanCommand.ExecuteAsync(null);

        await SetEmptyFolders(model, true);

        Assert.Contains("No empty folders", model.ToolMessage);
        Assert.Equal(["a.bin"], model.Root!.Children.Select(child => child.Name));
    }

    [Fact]
    public async Task CollapseAllClosesEveryFolderBelowTheTopOneAndLeavesTheTopOneOpen()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        model.Root!.IsExpanded = true;
        var media = RowNamed(model.Root, "Media");
        media.IsExpanded = true;
        RowNamed(model.Root, "Docs").IsExpanded = true;

        Action(model, "collapse-all").RunCommand.Execute(null);

        Assert.True(model.Root.IsExpanded);
        Assert.False(media.IsExpanded);
        Assert.False(RowNamed(model.Root, "Docs").IsExpanded);
    }

    [Fact]
    public async Task SortingAndCollapsingAreWrittenToTheActivityLog()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);

        Action(model, "sort-by-name").IsChecked = true;
        Action(model, "sort-by-name").IsChecked = false;
        Action(model, "collapse-all").RunCommand.Execute(null);

        Assert.Contains(model.Log.Lines, line => line.Text == "[Sort by name] The tree is sorted by name, folders first.");
        Assert.Contains(model.Log.Lines, line => line.Text == "[Sort by name] The tree is sorted by size again.");
        Assert.Contains(model.Log.Lines, line => line.Text == "[Collapse all] Closed every open folder.");
    }

    [Fact]
    public async Task TurningEmptyFoldersOffIsLogged()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        await SetEmptyFolders(model, true);

        await SetEmptyFolders(model, false);

        Assert.Contains(model.Log.Lines, line => line.Text == "[Empty folders] Showing every file and folder again.");
    }

    [Fact]
    public async Task ShowDuplicatesIsLogged()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);

        Action(model, "show-duplicates").RunCommand.Execute(null);

        Assert.Contains(model.Log.Lines, line => line.Text == "[Show duplicates] Opening the Duplicates tab.");
    }

    [Fact]
    public async Task ShowDuplicatesOpensTheDuplicatesTab()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);

        Action(model, "show-duplicates").RunCommand.Execute(null);

        Assert.Equal("Duplicates", model.SelectedTool?.Title);
    }

    [Fact]
    public async Task ShowDuplicatesIsUnavailableWhenThereIsNoDuplicatesTab()
    {
        var model = Create(new AnalyzerTool("other", "Other", "Something else.", "M0,0 L8,8", NeedsScan: true, _ => new object()));
        await model.ScanCommand.ExecuteAsync(null);

        Assert.False(Action(model, "show-duplicates").IsAvailable);
    }

    [Fact]
    public async Task ANewScanTurnsTheTogglesOffAndForgetsThePickedRow()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        RowNamed(model.Root!, "z.bin").IsSelected = true;
        Action(model, "sort-by-name").IsChecked = true;
        await SetEmptyFolders(model, true);

        await model.ScanCommand.ExecuteAsync(null);

        Assert.False(Action(model, "sort-by-name").IsChecked);
        Assert.False(Action(model, "empty-folders").IsChecked);
        Assert.Null(model.SelectedNode);
        Assert.Equal(["Media", "z.bin", "Docs", "Empty"], model.Root!.Children.Select(child => child.Name));
    }

    [Fact]
    public async Task NoActionIsAvailableWhileAScanRuns()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);

        model.State = AnalyzerState.Scanning;

        Assert.All(model.ActionItems, item => Assert.False(item.IsAvailable, item.Action.Id));
    }

    [Fact]
    public async Task TheCaptionFollowsAnActionPointedAtThenGoesBackToTheHintOrBlankOnceThereIsAScan()
    {
        var model = Create();
        Assert.Equal(AnalyzerViewModel.NoScanHint, model.CaptionText);

        model.HoverAction(Action(model, "collapse-all").Action);
        Assert.Equal("Closes every open folder in the results.", model.CaptionText);

        model.HoverAction(null);
        Assert.Equal(AnalyzerViewModel.NoScanHint, model.CaptionText);

        await model.ScanCommand.ExecuteAsync(null);
        Assert.Equal(string.Empty, model.CaptionText);
    }

    private AnalyzerViewModel CreateWithEmptyFolderSearch(Func<DiskNode, IReadOnlySet<DiskNode>> search) =>
        new(() => { }, new TreeScanner(BuildTree), () => [], () => null, _copied.Add,
            tools: [new AnalyzerTool("duplicates", "Duplicates", "Finds identical files.", "M0,0 L8,8", NeedsScan: true, _ => new object())],
            resolvePath: AnalyzerViewModelTests.ResolveNow, revealInExplorer: _revealed.Add, findEmptyFolders: search)
        {
            TargetText = _folder.FullName,
        };

    [Fact]
    public async Task EmptyFoldersSwitchedOffWhileItIsStillLookingStaysOffAndTheTreeStaysWhole()
    {
        using var gate = new ManualResetEventSlim();
        var model = CreateWithEmptyFolderSearch(root =>
        {
            gate.Wait(TimeSpan.FromSeconds(10));
            return EmptyFolderFilter.Build(root);
        });
        await model.ScanCommand.ExecuteAsync(null);
        var item = Action(model, "empty-folders");

        item.IsChecked = true;
        var lookingStill = item.Completion;
        item.IsChecked = false;
        await item.Completion;
        gate.Set();
        await lookingStill;

        Assert.False(item.IsChecked);
        Assert.Contains(model.Root!.Children, row => row.Name == "z.bin");
    }

    [Fact]
    public async Task SortingByNameKeepsEveryFolderThePersonHadOpen()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        RowNamed(model.Root!, "Media").IsExpanded = true;
        RowNamed(model.Root!, "Docs").IsExpanded = true;
        RowNamed(RowNamed(model.Root!, "Media"), "Hollow").IsExpanded = true;

        var sort = Action(model, "sort-by-name");
        sort.IsChecked = true;
        await sort.Completion;

        Assert.True(RowNamed(model.Root!, "Media").IsExpanded);
        Assert.True(RowNamed(model.Root!, "Docs").IsExpanded);
        Assert.True(RowNamed(RowNamed(model.Root!, "Media"), "Hollow").IsExpanded);
        Assert.False(RowNamed(model.Root!, "Empty").IsExpanded);
    }

    [Fact]
    public async Task TurningEmptyFoldersOffAgainBringsBackTheFoldersThatWereOpenBefore()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);
        RowNamed(model.Root!, "Docs").IsExpanded = true;

        await SetEmptyFolders(model, true);
        await SetEmptyFolders(model, false);

        Assert.True(RowNamed(model.Root!, "Docs").IsExpanded);
    }

    [Fact]
    public async Task PickingAFileTheEmptyFoldersViewHidesKeepsTheCurrentPickAndSaysWhy()
    {
        AnalyzerContext? context = null;
        var probe = new AnalyzerTool("probe", "Probe", "Picks things.", "M0,0 L8,8", NeedsScan: true, given => { context = given; return new object(); });
        var model = Create(probe);
        await model.ScanCommand.ExecuteAsync(null);
        model.SelectToolCommand.Execute(probe);
        await SetEmptyFolders(model, true);
        RowNamed(model.Root!, "Empty").IsSelected = true;
        var hiddenFile = RowNamed(model.Root!, "Empty").Node.Parent!.Children.Single(node => node.Name == "z.bin");

        context!.Select(hiddenFile);

        Assert.Equal("Empty", model.SelectedNode?.Name);
        Assert.Contains("hidden", model.ToolMessage);
    }

    [Fact]
    public async Task ShowDuplicatesWhileDuplicatesIsAlreadyOpenKeepsTheOpenSearch()
    {
        var model = Create();
        await model.ScanCommand.ExecuteAsync(null);

        Action(model, "show-duplicates").RunCommand.Execute(null);
        var firstPanel = model.ToolPanel;
        Action(model, "show-duplicates").RunCommand.Execute(null);

        Assert.NotNull(firstPanel);
        Assert.Same(firstPanel, model.ToolPanel);
    }

    [Fact]
    public void ExplorerIsStartedFromTheWindowsFolderNotFoundBySearchingTheCurrentFolder()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        Assert.Equal(expected, AnalyzerViewModel.ExplorerPath);
        Assert.True(Path.IsPathFullyQualified(AnalyzerViewModel.ExplorerPath));
    }

    [Theory]
    [InlineData(@"C:\Users\Sam\a b.txt", "/select,\"C:\\Users\\Sam\\a b.txt\"")]
    [InlineData(@"C:\", @"C:\")]
    public void ExplorerIsAskedToSelectTheItemButAWholeDriveIsJustOpened(string path, string expectedArguments) =>
        Assert.Equal(expectedArguments, AnalyzerViewModel.ExplorerArguments(path));
}
