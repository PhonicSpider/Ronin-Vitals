using System.IO;
using RoninVitals.Analyzer;
using RoninVitals.Analyzer.Tools;

namespace RoninVitals.Tests;

public sealed class DuplicatesPanelTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("analyzer-duplicates");

    public void Dispose() => _folder.Delete(recursive: true);

    private DiskNode Write(string name, byte[] content)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, content);
        return new DiskNode { Name = name, FullPath = path, SizeBytes = content.Length };
    }

    private DiskNode Tree(params DiskNode[] files)
    {
        var root = new DiskNode { Name = "root", FullPath = _folder.FullName, IsDirectory = true };
        foreach (var file in files)
        {
            file.Parent = root;
            root.Children.Add(file);
            root.SizeBytes += file.SizeBytes;
        }

        return root;
    }

    private DuplicatesPanel Panel(DiskNode root, RecordingLog? log = null, Action<DiskNode?>? select = null, CancellationToken cancellationToken = default) =>
        new(PanelTestKit.Context(root, log, select, cancellationToken));

    private DiskNode TwoCopiesAndAnOddOne()
    {
        var content = new byte[2_048];
        return Tree(Write("one.bin", content), Write("two.bin", content), Write("other.bin", new byte[2_048].Select(_ => (byte)7).ToArray()));
    }

    [Fact]
    public void NothingIsReadUntilThePersonPressesFind()
    {
        var panel = Panel(TwoCopiesAndAnOddOne());

        Assert.Empty(panel.Rows);
        Assert.Equal("Find duplicates", panel.ActionText);
        Assert.False(panel.IsWorking);
    }

    [Fact]
    public async Task AGroupShowsAHeaderWithTheWasteThenEachCopy()
    {
        var panel = Panel(TwoCopiesAndAnOddOne());
        panel.SelectedMinimumSize = panel.MinimumSizeChoices.First();

        await panel.FindOrStopCommand.ExecuteAsync(null);

        Assert.Equal(3, panel.Rows.Count);
        Assert.True(panel.Rows[0].IsHeader);
        Assert.Contains("2 copies", panel.Rows[0].Text);
        Assert.Contains("2 KB", panel.Rows[0].Text);
        Assert.Equal(["one.bin", "two.bin"], panel.Rows.Skip(1).Select(row => row.Node!.Name).Order());
        Assert.Contains("1 group", panel.SummaryText);
    }

    [Fact]
    public async Task TheMinimumSizeLeavesOutSmallerFiles()
    {
        var panel = Panel(TwoCopiesAndAnOddOne());
        panel.SelectedMinimumSize = panel.MinimumSizeChoices.Single(choice => choice.Bytes == 1_048_576);

        await panel.FindOrStopCommand.ExecuteAsync(null);

        Assert.Empty(panel.Rows);
        Assert.Contains("No duplicate", panel.SummaryText);
    }

    [Fact]
    public async Task PickingACopySelectsItInTheTreeAndPickingAHeaderDoesNothing()
    {
        var picked = new List<DiskNode?>();
        var panel = Panel(TwoCopiesAndAnOddOne(), select: picked.Add);
        panel.SelectedMinimumSize = panel.MinimumSizeChoices.First();
        await panel.FindOrStopCommand.ExecuteAsync(null);

        panel.SelectedRow = panel.Rows[0];
        panel.SelectedRow = panel.Rows[1];

        Assert.Equal(panel.Rows[1].Node, Assert.Single(picked));
    }

    [Fact]
    public async Task ASearchThatIsStoppedSaysSoAndLeavesNoHalfResult()
    {
        using var stop = new CancellationTokenSource();
        var log = new RecordingLog();
        var panel = Panel(TwoCopiesAndAnOddOne(), log, cancellationToken: stop.Token);
        panel.SelectedMinimumSize = panel.MinimumSizeChoices.First();
        await stop.CancelAsync();

        await panel.FindOrStopCommand.ExecuteAsync(null);

        Assert.Empty(panel.Rows);
        Assert.Contains("stopped", panel.SummaryText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(log.Lines, line => line.StartsWith("[Duplicates]") && line.Contains("stopped", StringComparison.OrdinalIgnoreCase));
        Assert.False(panel.IsWorking);
    }

    [Fact]
    public async Task TheLogRecordsWhatWasLookedForAndWhatWasFound()
    {
        var log = new RecordingLog();
        var panel = Panel(TwoCopiesAndAnOddOne(), log);
        panel.SelectedMinimumSize = panel.MinimumSizeChoices.First();

        await panel.FindOrStopCommand.ExecuteAsync(null);

        Assert.Contains(log.Lines, line => line.StartsWith("[Duplicates] Looking") && line.Contains("Any size"));
        Assert.Contains(log.Lines, line => line.StartsWith("[Duplicates] Found 1 group"));
    }

    [Fact]
    public async Task ClearingTheMinimumSizeChoiceKeepsTheLastOneSoFindStillWorks()
    {
        var panel = Panel(TwoCopiesAndAnOddOne());

        panel.SelectedMinimumSize = null!;
        await panel.FindOrStopCommand.ExecuteAsync(null);

        Assert.Equal(1024 * 1024, panel.SelectedMinimumSize.Bytes);
        Assert.False(string.IsNullOrEmpty(panel.SummaryText));
    }
}
