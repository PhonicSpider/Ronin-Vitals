using System.IO;
using RoninVitals.Analyzer;
using RoninVitals.ViewModels;

namespace RoninVitals.Tests;

public sealed class AnalyzerToolSlotTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("analyzer-tools");
    private readonly List<AnalyzerContext> _contexts = [];
    private Exception? _panelFailure;

    public void Dispose() => _folder.Delete(recursive: true);

    private sealed record Panel(string Name);

    private AnalyzerTool QuickTool(string id = "quick") =>
        new(id, "Quick look", "Shows something without a scan.", "M0,0 L8,8", NeedsScan: false, MakePanel);

    private AnalyzerTool ScanTool(string id = "sizes") =>
        new(id, "Biggest items", "Ranks what is taking the space.", "M0,0 L8,8", NeedsScan: true, MakePanel);

    private object MakePanel(AnalyzerContext context)
    {
        if (_panelFailure is not null) throw _panelFailure;

        _contexts.Add(context);
        context.Log.Write(RoninVitals.Models.ConsoleLineKind.Output, "[Tool] panel opened");
        return new Panel("panel");
    }

    private sealed class StubScanner : IAnalyzerScanner
    {
        public DiskNode? Tree;

        public Task<ScanOutcome> ScanAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
        {
            Tree = new DiskNode { Name = "Data", FullPath = target.FullPath, IsDirectory = true, SizeBytes = 300 };
            Tree.Children.Add(new DiskNode { Name = "a.bin", FullPath = target.FullPath + @"\a.bin", SizeBytes = 300, Parent = Tree });
            return Task.FromResult(new ScanOutcome(Tree, "Directory walk", TimeSpan.FromSeconds(1), 1));
        }
    }

    private (AnalyzerViewModel Model, StubScanner Scanner) Create(params AnalyzerTool[] tools)
    {
        var scanner = new StubScanner();
        var model = new AnalyzerViewModel(() => { }, scanner, () => [], () => null, _ => { }, tools: tools, resolvePath: AnalyzerViewModelTests.ResolveNow) { TargetText = _folder.FullName };
        return (model, scanner);
    }

    [Fact]
    public void WithNoToolsThereIsNoStripAndAPlainPlaceholder()
    {
        var (model, _) = Create();

        Assert.False(model.HasTools);
        Assert.Empty(model.ToolItems);
        Assert.Null(model.ToolPanel);
        Assert.False(string.IsNullOrWhiteSpace(model.ToolPlaceholderText));
    }

    [Fact]
    public void AToolThatNeedsNoScanBuildsItsPanelAtOnceAndItsContextLogsToTheActivityLog()
    {
        var (model, _) = Create(QuickTool(), ScanTool());

        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);

        Assert.Equal("Quick look", model.SelectedTool?.Title);
        Assert.IsType<Panel>(model.ToolPanel);
        Assert.Null(_contexts.Single().ScanRoot);
        Assert.Contains(model.Log.Lines, line => line.Text == "[Tool] panel opened");
        Assert.True(model.ToolItems[0].IsSelected);
    }

    [Fact]
    public void AToolThatNeedsAScanDoesNothingBeforeOneAndSaysWhyInPlainWords()
    {
        var (model, _) = Create(QuickTool(), ScanTool());
        var item = model.ToolItems[1];
        Assert.False(item.IsAvailable);

        model.SelectToolCommand.Execute(item.Tool);

        Assert.Null(model.SelectedTool);
        Assert.Null(model.ToolPanel);
        Assert.Contains("Biggest items", model.ToolMessage);
        Assert.Contains("scan", model.ToolMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_contexts);
    }

    [Fact]
    public void PickingAnUnavailableToolTwiceRaisesItsMessageTwiceSoItIsSpokenTwice()
    {
        var (model, _) = Create(QuickTool(), ScanTool());
        var changes = 0;
        model.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(AnalyzerViewModel.ToolMessage)) changes++; };

        model.SelectToolCommand.Execute(model.ToolItems[1].Tool);
        model.SelectToolCommand.Execute(model.ToolItems[1].Tool);

        Assert.Equal(3, changes);
    }

    [Fact]
    public async Task AfterAScanTheToolGetsTheScanRoot()
    {
        var (model, scanner) = Create(ScanTool());
        await model.ScanCommand.ExecuteAsync(null);
        Assert.True(model.ToolItems[0].IsAvailable);

        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);

        Assert.Same(scanner.Tree, _contexts.Single().ScanRoot);
        Assert.IsType<Panel>(model.ToolPanel);
        Assert.Null(model.ToolMessage);
    }

    [Fact]
    public async Task ACancelledScanThatKeptAnEarlierResultStillAllowsTheTool()
    {
        var (model, _) = Create(ScanTool());
        await model.ScanCommand.ExecuteAsync(null);
        model.State = AnalyzerState.Cancelled;

        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);

        Assert.IsType<Panel>(model.ToolPanel);
    }

    [Fact]
    public void APanelThatThrowsLeavesNoPanelLogsTheFailureAndDoesNotCrash()
    {
        var (model, _) = Create(QuickTool());
        _panelFailure = new InvalidOperationException("template missing");

        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);

        Assert.Null(model.ToolPanel);
        Assert.Null(model.SelectedTool);
        Assert.Contains(model.Log.Lines, line => line.Text.Contains("template missing"));
        Assert.DoesNotContain("template missing", model.ToolMessage);
        Assert.False(string.IsNullOrWhiteSpace(model.ToolMessage));
    }

    [Fact]
    public async Task LeavingTheScreenCancelsTheOpenToolsToken()
    {
        var (model, _) = Create(QuickTool());
        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);
        Assert.False(_contexts.Single().CancellationToken.IsCancellationRequested);

        await model.CanLeaveAsync();

        Assert.True(_contexts.Single().CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public void PickingAnotherToolCancelsTheFirstOnesToken()
    {
        var (model, _) = Create(QuickTool("one"), QuickTool("two"));

        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);
        model.SelectToolCommand.Execute(model.ToolItems[1].Tool);

        Assert.True(_contexts[0].CancellationToken.IsCancellationRequested);
        Assert.False(_contexts[1].CancellationToken.IsCancellationRequested);
        Assert.False(model.ToolItems[0].IsSelected);
        Assert.True(model.ToolItems[1].IsSelected);
    }

    [Fact]
    public async Task ANewScanClosesAToolThatWorkedOnTheOldResultButNotOneThatDidNot()
    {
        var (model, _) = Create(QuickTool(), ScanTool());
        await model.ScanCommand.ExecuteAsync(null);
        model.SelectToolCommand.Execute(model.ToolItems[1].Tool);

        await model.ScanCommand.ExecuteAsync(null);

        Assert.True(_contexts[0].CancellationToken.IsCancellationRequested);
        Assert.Null(model.ToolPanel);
        Assert.Null(model.SelectedTool);

        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);
        await model.ScanCommand.ExecuteAsync(null);
        Assert.IsType<Panel>(model.ToolPanel);
        Assert.False(_contexts[^1].CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public async Task TheCaptionFollowsTheToolPointedAtAndNeverRepeatsTheOpenToolsOwnDescription()
    {
        var (model, _) = Create(QuickTool(), ScanTool());
        Assert.Equal(AnalyzerViewModel.NoScanHint, model.CaptionText);

        model.HoverTool(model.ToolItems[1].Tool);
        Assert.Equal("Ranks what is taking the space.", model.CaptionText);

        model.HoverTool(null);
        Assert.Equal(AnalyzerViewModel.NoScanHint, model.CaptionText);

        await model.ScanCommand.ExecuteAsync(null);
        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);
        Assert.Equal(string.Empty, model.CaptionText);
    }

    [Fact]
    public async Task AToolCanSelectAResultInTheTree()
    {
        var (model, scanner) = Create(ScanTool());
        await model.ScanCommand.ExecuteAsync(null);
        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);

        _contexts.Single().Select(scanner.Tree!.Children[0]);

        Assert.True(model.Root!.IsExpanded);
        Assert.True(model.Root.Children[0].IsSelected);

        _contexts.Single().Select(null);
        Assert.False(model.Root.Children[0].IsSelected);
    }

    [Fact]
    public async Task SelectingANodeThatIsNotInTheTreeChangesNothing()
    {
        var (model, _) = Create(ScanTool());
        await model.ScanCommand.ExecuteAsync(null);
        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);

        _contexts.Single().Select(new DiskNode { Name = "elsewhere", FullPath = @"Z:\elsewhere" });

        Assert.False(model.Root!.Children[0].IsSelected);
    }

    [Fact]
    public void PickingATabOpensItsToolAndThePickedToolShowsAsTheSelectedTab()
    {
        var (model, _) = Create(QuickTool("one"), QuickTool("two"));

        model.SelectedToolItem = model.ToolItems[1];

        Assert.Equal("two", model.SelectedTool?.Id);
        Assert.IsType<Panel>(model.ToolPanel);
        Assert.Same(model.ToolItems[1], model.SelectedToolItem);
    }

    [Fact]
    public async Task APickedTabThatCannotOpenYetSnapsBackToWhatWasOpenAndSaysWhy()
    {
        var (model, _) = Create(QuickTool("quick"), ScanTool("sizes"));
        model.SelectedToolItem = model.ToolItems[0];

        model.SelectedToolItem = model.ToolItems[1];

        Assert.Equal("quick", model.SelectedTool?.Id);
        Assert.Same(model.ToolItems[0], model.SelectedToolItem);
        Assert.Contains("needs a finished scan", model.ToolMessage, StringComparison.OrdinalIgnoreCase);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ANewScanThatClosesAToolAlsoUnselectsItsTab()
    {
        var (model, _) = Create(ScanTool());
        await model.ScanCommand.ExecuteAsync(null);
        model.SelectedToolItem = model.ToolItems[0];
        Assert.NotNull(model.ToolPanel);

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Null(model.SelectedToolItem);
        Assert.Null(model.SelectedTool);
    }

    [Fact]
    public void OpeningAToolFromTheCommandSelectsItsTabToo()
    {
        var (model, _) = Create(QuickTool());

        model.SelectToolCommand.Execute(model.ToolItems[0].Tool);

        Assert.Same(model.ToolItems[0], model.SelectedToolItem);
    }
}
