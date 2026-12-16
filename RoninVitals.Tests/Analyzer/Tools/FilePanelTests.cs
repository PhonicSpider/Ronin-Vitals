using RoninVitals.Analyzer;
using RoninVitals.Analyzer.Tools;
using static RoninVitals.Tests.TreeBuilder;

namespace RoninVitals.Tests;

public class FilePanelTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    private static DiskNode Sample() => Folder(@"C:\",
        Folder(@"C:\Videos", File(@"C:\Videos\holiday.mkv", 5_000_000_000, Now.AddYears(-3)), File(@"C:\Videos\clip.mp4", 40_000_000, Now.AddMonths(-1))),
        File(@"C:\old.iso", 2_000_000_000, Now.AddYears(-6)),
        File(@"C:\tiny.txt", 100, Now.AddYears(-8)));

    [Fact]
    public async Task TheLargestFilesPanelListsTheBiggestFirstWithSizeFolderAndDate()
    {
        var panel = new LargestFilesPanel(PanelTestKit.Context(Sample()));
        await panel.Loading;

        Assert.Equal(["holiday.mkv", "old.iso", "clip.mp4", "tiny.txt"], panel.Rows.Select(row => row.Name));
        var first = panel.Rows[0];
        Assert.Equal(@"C:\Videos", first.FolderPath);
        Assert.Equal("4.7 GB", first.SizeText);
        Assert.Equal(Now.AddYears(-3).ToLocalTime().ToString("yyyy-MM-dd"), first.ModifiedText);
        Assert.Contains("holiday.mkv", first.AutomationName);
        Assert.Contains("4.7 GB", first.AutomationName);
        Assert.False(panel.IsWorking);
    }

    [Fact]
    public async Task ChangingHowManyFilesToListRefreshesTheList()
    {
        var panel = new LargestFilesPanel(PanelTestKit.Context(Sample()));
        await panel.Loading;

        panel.SelectedCount = 10;
        await panel.Loading;
        Assert.Equal(4, panel.Rows.Count);

        panel.SelectedCount = 25;
        await panel.Loading;
        Assert.Equal(4, panel.Rows.Count);
        Assert.Contains("4 files", panel.SummaryText);
    }

    [Fact]
    public async Task PickingARowSelectsThatFileInTheTreeAndPickingNothingClearsIt()
    {
        var picked = new List<DiskNode?>();
        var panel = new LargestFilesPanel(PanelTestKit.Context(Sample(), select: picked.Add));
        await panel.Loading;

        panel.SelectedRow = panel.Rows[1];
        panel.SelectedRow = null;

        Assert.Equal(@"C:\old.iso", picked[0]?.FullPath);
        Assert.Null(picked[1]);
    }

    [Fact]
    public async Task TheLargestFilesPanelWritesWhatItDidToTheActivityLog()
    {
        var log = new RecordingLog();
        var panel = new LargestFilesPanel(PanelTestKit.Context(Sample(), log));
        await panel.Loading;

        Assert.Contains(log.Lines, line => line.StartsWith("[Largest files]") && line.Contains('4'));
    }

    [Fact]
    public async Task AnEmptyScanGivesAnEmptyListAndSaysSo()
    {
        var panel = new LargestFilesPanel(PanelTestKit.Context(Folder(@"C:\Empty")));
        await panel.Loading;

        Assert.Empty(panel.Rows);
        Assert.Contains("No files", panel.SummaryText);
    }

    [Fact]
    public async Task OldAndUnusedStartsAtTwoYearsAndTenMegabytesAndListsOnlyWhatMatches()
    {
        var panel = new OldAndUnusedPanel(PanelTestKit.Context(Sample()), () => Now);
        await panel.Loading;

        Assert.Equal("2 years", panel.SelectedAge.Label);
        Assert.Equal("10 MB or more", panel.SelectedSize.Label);
        Assert.Equal(["holiday.mkv", "old.iso"], panel.Rows.Select(row => row.Name));
        Assert.StartsWith("Last changed", panel.Rows[0].ModifiedText);
    }

    [Fact]
    public async Task ChangingTheAgeOrTheSizeRefreshesTheList()
    {
        var panel = new OldAndUnusedPanel(PanelTestKit.Context(Sample()), () => Now);
        await panel.Loading;

        panel.SelectedAge = panel.AgeChoices.Single(choice => choice.Years == 5);
        await panel.Loading;
        Assert.Equal(["old.iso"], panel.Rows.Select(row => row.Name));

        panel.SelectedSize = panel.SizeChoices.First();
        await panel.Loading;
        Assert.Equal(["old.iso", "tiny.txt"], panel.Rows.Select(row => row.Name));
    }

    [Fact]
    public async Task OldAndUnusedLogsTheSizeChoiceWithItsCapitalLetters()
    {
        var log = new RecordingLog();
        var panel = new OldAndUnusedPanel(PanelTestKit.Context(Sample(), log), () => Now);
        await panel.Loading;

        Assert.Contains(log.Lines, line => line.Contains("10 MB or more"));
    }

    [Fact]
    public async Task OldAndUnusedSaysPlainlyThatItGoesByTheLastTimeAFileWasWritten()
    {
        var panel = new OldAndUnusedPanel(PanelTestKit.Context(Sample()), () => Now);
        await panel.Loading;

        Assert.Contains("last time", panel.Note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FileTypesListsTheBiggestKindFirstWithItsShareOfAllFiles()
    {
        var panel = new FileTypesPanel(PanelTestKit.Context(Folder(@"C:\", File(@"C:\a.iso", 750), File(@"C:\b.txt", 150), File(@"C:\c.txt", 100))));
        await panel.Loading;

        Assert.Equal([".iso", ".txt"], panel.Rows.Select(row => row.Extension));
        Assert.Equal(0.75, panel.Rows[0].ShareFraction, 3);
        Assert.Equal("2 files", panel.Rows[1].FilesText);
        Assert.Equal("1 file", panel.Rows[0].FilesText);
        Assert.Contains(".iso", panel.Rows[0].AutomationName);
        Assert.Contains("75 percent", panel.Rows[0].AutomationName);
    }

    [Fact]
    public async Task FileTypesShowsOnlyTheBiggestOnesAndSaysHowManyThereAre()
    {
        var files = Enumerable.Range(0, FileTypesPanel.MaxRows + 20).Select(index => File($@"C:\f{index}.t{index}", 1_000 - index)).ToArray();
        var panel = new FileTypesPanel(PanelTestKit.Context(Folder(@"C:\", files)));
        await panel.Loading;

        Assert.Equal(FileTypesPanel.MaxRows, panel.Rows.Count);
        Assert.Contains((FileTypesPanel.MaxRows + 20).ToString(), panel.SummaryText);
    }

    [Fact]
    public async Task WindowsSpaceListsWhatWasFoundBiggestFirstThenWhatWasNotInTheScan()
    {
        var root = Folder(@"C:\", File(@"C:\hiberfil.sys", 100), Folder(@"C:\Windows", Folder(@"C:\Windows\Temp", File(@"C:\Windows\Temp\a", 900))));
        var panel = new WindowsSpacePanel(PanelTestKit.Context(root));
        await panel.Loading;

        Assert.Equal("Windows temp files", panel.Rows[0].Title);
        Assert.Equal("Hibernation file", panel.Rows[1].Title);
        Assert.True(panel.Rows[0].WasFound);
        var missing = panel.Rows.Last();
        Assert.False(missing.WasFound);
        Assert.Equal("Not in this scan", missing.SizeText);
        Assert.Contains("2 of", panel.SummaryText);
    }

    [Fact]
    public async Task PickingAWindowsPlaceSelectsItInTheTreeButAPlaceThatIsNotThereDoesNothing()
    {
        var picked = new List<DiskNode?>();
        var root = Folder(@"C:\", File(@"C:\hiberfil.sys", 100));
        var panel = new WindowsSpacePanel(PanelTestKit.Context(root, select: picked.Add));
        await panel.Loading;

        panel.SelectedRow = panel.Rows.First(row => row.WasFound);
        panel.SelectedRow = panel.Rows.First(row => !row.WasFound);

        Assert.Equal(@"C:\hiberfil.sys", Assert.Single(picked)?.FullPath);
    }

    [Fact]
    public async Task ClearingTheAgeOrSizeChoiceKeepsTheLastOneAndTheListStillRefreshes()
    {
        var panel = new OldAndUnusedPanel(PanelTestKit.Context(Sample()), () => Now);
        await panel.Loading;

        panel.SelectedAge = null!;
        panel.SelectedSize = null!;
        await panel.Loading;

        Assert.NotNull(panel.SelectedAge);
        Assert.NotNull(panel.SelectedSize);
        Assert.Equal(2, panel.SelectedAge.Years);
        Assert.NotEmpty(panel.Rows);
    }

    private sealed class ProbePanel(AnalyzerContext context) : AnalyzerPanelBase(context, "Probe")
    {
        public Task Run(Func<CancellationToken, int> work, Action<int> show) => ComputeAsync(work, show);
    }

    [Fact]
    public async Task ANewerRequestCancelsTheOlderOneWhileItIsStillRunningAndItsResultIsNeverShown()
    {
        var panel = new ProbePanel(PanelTestKit.Context(Sample()));
        var firstStarted = new ManualResetEventSlim();
        var shown = new List<int>();
        var firstSawCancel = false;

        var first = panel.Run(token =>
        {
            firstStarted.Set();
            firstSawCancel = token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return 1;
        }, shown.Add);
        firstStarted.Wait(TimeSpan.FromSeconds(5));
        var second = panel.Run(_ => 2, shown.Add);
        await Task.WhenAll(first, second);

        Assert.True(firstSawCancel, "the first job was never told to stop");
        Assert.Equal([2], shown);
    }

    [Fact]
    public void RankingStopsWhenItIsToldToCancel()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => FileRanking.Largest(Sample(), 10, cancellation.Token));
        Assert.Throws<OperationCanceledException>(() => FileRanking.Stale(Sample(), Now, 0, 10, cancellation.Token));
    }
}
