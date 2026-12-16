using System.IO;
using RoninVitals.Analyzer;
using RoninVitals.Analyzer.Tools;
using Tree = RoninVitals.Tests.TreeBuilder;

namespace RoninVitals.Tests;

public sealed class ExportPanelTests : IDisposable
{
    private static readonly DateTimeOffset Made = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("analyzer-export");

    public void Dispose() => _folder.Delete(recursive: true);

    private static DiskNode Sample() => Tree.Folder(@"C:\", Tree.File(@"C:\big.iso", 9_000), Tree.File(@"C:\small.txt", 10));

    private ExportPanel Panel(Func<string, ExportFormat, string?> choosePath, RecordingLog? log = null) =>
        new(PanelTestKit.Context(Sample(), log), choosePath, () => Made);

    [Fact]
    public async Task TheTextReportIsWrittenWhereThePersonChoseAndTheMessageSaysSo()
    {
        var target = Path.Combine(_folder.FullName, "report.txt");
        var log = new RecordingLog();
        var panel = Panel((_, _) => target, log);

        await panel.SaveCommand.ExecuteAsync(null);

        Assert.Contains(@"Disk report for C:\", await File.ReadAllTextAsync(target));
        Assert.Contains(target, panel.ResultMessage);
        Assert.Contains(log.Lines, line => line.StartsWith("[Export]") && line.Contains(target));
    }

    [Fact]
    public async Task TheFileListFormatWritesACsvWithAHeader()
    {
        var target = Path.Combine(_folder.FullName, "files.csv");
        var panel = Panel((_, _) => target);
        panel.SelectedFormat = panel.FormatChoices.Single(format => format.Extension == ".csv");

        await panel.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("Path,Size (bytes),Last written (UTC)", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task TheSaveDialogIsOfferedANameWithTheDateAndTheChosenFormat()
    {
        string? offeredName = null;
        ExportFormat? offeredFormat = null;
        var panel = Panel((name, format) => { offeredName = name; offeredFormat = format; return null; });

        await panel.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Disk report 2026-12-14.txt", offeredName);
        Assert.Equal(".txt", offeredFormat?.Extension);
    }

    [Fact]
    public async Task CancellingTheSaveDialogWritesNothingAndSaysNothingWasSaved()
    {
        var panel = Panel((_, _) => null);

        await panel.SaveCommand.ExecuteAsync(null);

        Assert.Empty(_folder.GetFiles());
        Assert.Contains("Nothing was saved", panel.ResultMessage);
    }

    [Fact]
    public async Task APathThatCannotBeWrittenGivesAPlainMessageAndTheReasonGoesToTheLog()
    {
        var log = new RecordingLog();
        var panel = Panel((_, _) => Path.Combine(_folder.FullName, "missing folder", "report.txt"), log);

        await panel.SaveCommand.ExecuteAsync(null);

        Assert.Contains("Could not save", panel.ResultMessage);
        Assert.Contains(log.Lines, line => line.StartsWith("[Export]") && line.Contains("could not", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EveryFormatHasALabelADescriptionAndAFileFilter()
    {
        var panel = Panel((_, _) => null);
        await Task.CompletedTask;

        Assert.All(panel.FormatChoices, format =>
        {
            Assert.False(string.IsNullOrWhiteSpace(format.Label));
            Assert.False(string.IsNullOrWhiteSpace(format.Description));
            Assert.StartsWith(".", format.Extension);
            Assert.Contains("*" + format.Extension, format.FileFilter);
        });
    }

    [Fact]
    public async Task ClearingTheFormatChoiceKeepsTheLastOneSoSaveStillWorks()
    {
        var target = Path.Combine(_folder.FullName, "report.txt");
        var panel = Panel((_, _) => target);

        panel.SelectedFormat = null!;
        await panel.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(panel.SelectedFormat);
        Assert.True(File.Exists(target));
    }
}
