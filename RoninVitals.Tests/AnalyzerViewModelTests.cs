using System.IO;
using RoninVitals.Analyzer;
using RoninVitals.ViewModels;

namespace RoninVitals.Tests;

public sealed class AnalyzerViewModelTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("analyzer-vm");

    public void Dispose() => _folder.Delete(recursive: true);

    private static DiskNode Tree(string path)
    {
        var root = new DiskNode { Name = Path.GetFileName(path), FullPath = path, IsDirectory = true, SizeBytes = 300 };
        root.Children.Add(new DiskNode { Name = "a.bin", FullPath = path + @"\a.bin", SizeBytes = 300, Parent = root });
        return root;
    }

    private static ScanOutcome Outcome(string path, double seconds = 4, long items = 1_204_331) =>
        new(Tree(path), "Directory walk", TimeSpan.FromSeconds(seconds), items);

    private sealed class FakeScanner : IAnalyzerScanner
    {
        public int Calls;
        public TaskCompletionSource<ScanOutcome>? Gate;
        public Func<AnalyzerTarget, ScanOutcome> Result = target => Outcome(target.FullPath);
        public Exception? Failure;

        public List<Action<string>> Logs { get; } = [];

        public Task<ScanOutcome> ScanAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
        {
            Calls++;
            Logs.Add(writeLog);
            writeLog("[Fake] scanning");
            if (Failure is not null) return Task.FromException<ScanOutcome>(Failure);
            return Gate is null ? Task.FromResult(Result(target)) : Gate.Task.WaitAsync(cancellationToken);
        }
    }

    // Checks the path on the spot, so a test can read the state right after it presses Scan.
    internal static Task<AnalyzerPathResult> ResolveNow(string? text) => Task.FromResult(AnalyzerPathRules.Resolve(text));

    private AnalyzerViewModel Create(FakeScanner scanner, Action? home = null, Action<string>? copy = null, UserFolderShortcuts? shortcuts = null) =>
        new(home ?? (() => { }), scanner, () => [new DriveChoice(@"C:\", "Windows", 536_870_912_000)], () => shortcuts, copy ?? (_ => { }), resolvePath: ResolveNow)
        {
            TargetText = _folder.FullName,
        };

    [Fact]
    public void StartsIdleOfferingTheDrivesAndTheSignedInUsersFolders()
    {
        var model = Create(new FakeScanner(), shortcuts: new UserFolderShortcuts(@"C:\Users\Sam\Downloads", @"C:\Users\Sam\Desktop", @"C:\Users\Sam\Documents"));

        Assert.Equal(AnalyzerState.Idle, model.State);
        Assert.Equal(@"C:\", model.Choices[0].Path);
        Assert.Contains(model.Choices, choice => choice.Path == @"C:\Users\Sam\Downloads" && choice.Display.StartsWith("Downloads"));
        Assert.Equal(4, model.Choices.Count);
    }

    [Fact]
    public async Task AScanThatWasReplacedCanNoLongerWriteInTheLog()
    {
        var scanner = new FakeScanner();
        var model = Create(scanner);
        await model.ScanCommand.ExecuteAsync(null);
        await model.ScanCommand.ExecuteAsync(null);

        scanner.Logs[0]("late line from the first scan");

        Assert.DoesNotContain(model.Log.Lines, line => line.Text.Contains("late line"));
    }

    [Fact]
    public async Task ABadPathShowsTheProblemAndNeverCallsTheScanner()
    {
        var scanner = new FakeScanner();
        var model = Create(scanner);
        model.TargetText = "";

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(AnalyzerState.Idle, model.State);
        Assert.Contains("Pick a drive", model.PathProblem);
        Assert.Equal(0, scanner.Calls);
    }

    [Fact]
    public async Task AGoodScanEndsDoneWithTheResultAndAnAnnouncement()
    {
        var model = Create(new FakeScanner());

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(AnalyzerState.Done, model.State);
        Assert.NotNull(model.Root);
        Assert.Null(model.PathProblem);
        Assert.Equal($"Scanned {Path.TrimEndingDirectorySeparator(_folder.FullName)} in 4 seconds. {1_204_331:N0} items.", model.StateMessage);
    }

    [Fact]
    public async Task TheLogRecordsTheTargetAndTheEngineThatDidTheWork()
    {
        var model = Create(new FakeScanner());

        await model.ScanCommand.ExecuteAsync(null);

        var lines = model.Log.Lines.Select(line => line.Text).ToList();
        Assert.Contains(lines, line => line.Contains("Scanning") && line.Contains(Path.GetFileName(_folder.FullName)));
        Assert.Contains(lines, line => line.Contains("[Fake] scanning"));
        Assert.Contains(lines, line => line.Contains("Directory walk"));
    }

    [Fact]
    public async Task ScanningShowsAsScanningAndCancelKeepsTheResultFromBefore()
    {
        var scanner = new FakeScanner();
        var model = Create(scanner);
        await model.ScanCommand.ExecuteAsync(null);
        var before = model.Root;
        scanner.Gate = new TaskCompletionSource<ScanOutcome>();

        var running = model.ScanCommand.ExecuteAsync(null);
        Assert.Equal(AnalyzerState.Scanning, model.State);
        model.CancelCommand.Execute(null);
        await running;

        Assert.Equal(AnalyzerState.Cancelled, model.State);
        Assert.Same(before, model.Root);
        Assert.Contains("cancelled", model.StateMessage);
    }

    [Fact]
    public async Task AScannerThatThrowsEndsFailedWithAPlainMessageAndTheDetailInTheLog()
    {
        var model = Create(new FakeScanner { Failure = new InvalidOperationException("Cannot open volume") });

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(AnalyzerState.Failed, model.State);
        Assert.DoesNotContain("Cannot open volume", model.StateMessage);
        Assert.Contains(model.Log.Lines, line => line.Text.Contains("Cannot open volume"));
    }

    [Fact]
    public async Task AScanThatFailsAfterAnEarlierOneSaysTheEarlierResultIsStillShown()
    {
        var scanner = new FakeScanner();
        var model = Create(scanner);
        await model.ScanCommand.ExecuteAsync(null);
        scanner.Failure = new InvalidOperationException("The drive went away");

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(AnalyzerState.Failed, model.State);
        Assert.Contains("The earlier result is still shown", model.StateMessage);
    }

    [Fact]
    public async Task PressingScanTwiceWhileScanningStartsOneScanAndTheButtonStaysUsable()
    {
        var scanner = new FakeScanner { Gate = new TaskCompletionSource<ScanOutcome>() };
        var model = Create(scanner);

        var first = model.ScanCommand.ExecuteAsync(null);
        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(1, scanner.Calls);
        Assert.True(model.ScanCommand.CanExecute(null));
        scanner.Gate.SetResult(Outcome(_folder.FullName));
        await first;
        Assert.Equal(AnalyzerState.Done, model.State);
    }

    [Fact]
    public async Task ScanCancelThenScanAgainEndsWithTheSecondResult()
    {
        var scanner = new FakeScanner { Gate = new TaskCompletionSource<ScanOutcome>() };
        var model = Create(scanner);
        var first = model.ScanCommand.ExecuteAsync(null);
        model.CancelCommand.Execute(null);
        scanner.Gate = new TaskCompletionSource<ScanOutcome>();

        var second = model.ScanCommand.ExecuteAsync(null);
        scanner.Gate.SetResult(Outcome(_folder.FullName, items: 77));
        await Task.WhenAll(first, second);

        Assert.Equal(AnalyzerState.Done, model.State);
        Assert.Contains("77", model.StateMessage);
    }

    [Fact]
    public async Task LeavingMidScanCancelsItAndAllowsLeaving()
    {
        var scanner = new FakeScanner { Gate = new TaskCompletionSource<ScanOutcome>() };
        var model = Create(scanner);
        var running = model.ScanCommand.ExecuteAsync(null);

        var canLeave = await model.CanLeaveAsync();
        await running;

        Assert.True(canLeave);
        Assert.NotEqual(AnalyzerState.Scanning, model.State);
    }

    [Fact]
    public async Task TheTreeHasNoRowsBeforeAScanAndOneTopRowAfter()
    {
        var model = Create(new FakeScanner());
        var announced = new List<string?>();
        model.PropertyChanged += (_, args) => announced.Add(args.PropertyName);
        Assert.Empty(model.Roots);
        Assert.False(model.HasResult);

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Same(model.Root, Assert.Single(model.Roots));
        Assert.True(model.HasResult);
        Assert.Contains(nameof(AnalyzerViewModel.Roots), announced);
    }

    [Fact]
    public void BackGoesHome()
    {
        var wentHome = false;
        var model = Create(new FakeScanner(), home: () => wentHome = true);

        model.BackCommand.Execute(null);

        Assert.True(wentHome);
    }

    [Fact]
    public async Task AFileShowsItsSizeInsteadOfStartingAScan()
    {
        var scanner = new FakeScanner();
        var file = Path.Combine(_folder.FullName, "note.bin");
        File.WriteAllBytes(file, new byte[2048]);
        var model = Create(scanner);
        model.TargetText = file;

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(0, scanner.Calls);
        Assert.Equal(AnalyzerState.Idle, model.State);
        Assert.Contains("2 KB", model.StateMessage);
        Assert.Contains("folder", model.StateMessage);
    }

    [Fact]
    public void AFileThatVanishedAfterThePathWasCheckedIsDescribedWithoutThrowing()
    {
        var message = AnalyzerViewModel.DescribeFile(Path.Combine(_folder.FullName, "gone.bin"));

        Assert.Contains("gone.bin", message);
        Assert.Contains("can't be read", message);
        Assert.Contains("folder", message);
    }

    private AnalyzerViewModel CreateWithResolver(FakeScanner scanner, Func<string?, Task<AnalyzerPathResult>> resolve) =>
        new(() => { }, scanner, () => [], () => null, _ => { }, resolvePath: resolve) { TargetText = _folder.FullName };

    [Fact]
    public async Task CheckingThePathDoesNotHoldUpTheCaller()
    {
        var gate = new TaskCompletionSource<AnalyzerPathResult>();
        var scanner = new FakeScanner();
        var model = CreateWithResolver(scanner, _ => gate.Task);

        var running = model.ScanCommand.ExecuteAsync(null);

        Assert.False(running.IsCompleted);
        Assert.Equal(0, scanner.Calls);
        gate.SetResult(AnalyzerPathRules.Resolve(_folder.FullName));
        await running;
        Assert.Equal(1, scanner.Calls);
    }

    [Fact]
    public async Task PressingScanAgainWhileThePathIsBeingCheckedStartsOneScan()
    {
        var gate = new TaskCompletionSource<AnalyzerPathResult>();
        var scanner = new FakeScanner();
        var model = CreateWithResolver(scanner, _ => gate.Task);

        var first = model.ScanCommand.ExecuteAsync(null);
        var second = model.ScanCommand.ExecuteAsync(null);
        gate.SetResult(AnalyzerPathRules.Resolve(_folder.FullName));
        await Task.WhenAll(first, second);

        Assert.Equal(1, scanner.Calls);
    }

    [Fact]
    public void ThePathIsCheckedOnAnotherThreadThanTheOneThatAsked()
    {
        var callerThread = Environment.CurrentManagedThreadId;
        var checkedOnThread = -1;
        using var checkedIt = new ManualResetEventSlim();

        // The caller waits on an event, not on the task, so the work can't be run on the caller's own thread.
        _ = AnalyzerViewModel.ResolveInBackground("C:", text =>
        {
            checkedOnThread = Environment.CurrentManagedThreadId;
            checkedIt.Set();
            return AnalyzerPathRules.Resolve(text);
        });

        Assert.True(checkedIt.Wait(TimeSpan.FromSeconds(10)));
        Assert.NotEqual(callerThread, checkedOnThread);
    }

    [Fact]
    public async Task StartingAScanSaysWhatIsBeingScannedSoAScreenReaderHearsItBegin()
    {
        var scanner = new FakeScanner { Gate = new TaskCompletionSource<ScanOutcome>() };
        var model = Create(scanner);

        var running = model.ScanCommand.ExecuteAsync(null);

        Assert.Equal($"Scanning {Path.TrimEndingDirectorySeparator(_folder.FullName)}.", model.StateMessage);
        model.CancelCommand.Execute(null);
        await running;
    }

    [Fact]
    public async Task TheSamePathProblemTwiceIsRaisedTwiceSoItIsSpokenTwice()
    {
        var model = Create(new FakeScanner());
        model.TargetText = "a|b";
        var changes = 0;
        model.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(AnalyzerViewModel.PathProblem)) changes++; };

        await model.ScanCommand.ExecuteAsync(null);
        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(3, changes);
    }

    [Fact]
    public async Task CopyingTheLogHandsOverEveryLineAsText()
    {
        string? copied = null;
        var model = Create(new FakeScanner(), copy: text => copied = text);
        await model.ScanCommand.ExecuteAsync(null);

        model.CopyLogCommand.Execute(null);

        Assert.Contains("[Fake] scanning", copied);
        Assert.Equal(model.Log.Lines.Count, copied!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void TheLogCanBeHiddenAndShown()
    {
        var model = Create(new FakeScanner());
        var before = model.IsLogHidden;
        Assert.Equal("Hide", model.LogToggleText);

        model.ToggleLogCommand.Execute(null);

        Assert.NotEqual(before, model.IsLogHidden);
        Assert.Equal("Show", model.LogToggleText);
    }
}
