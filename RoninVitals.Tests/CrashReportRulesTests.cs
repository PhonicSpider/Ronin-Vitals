using System.IO;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public sealed class CrashReportRulesTests : IDisposable
{
    private static readonly DateTimeOffset Moment = new(2026, 12, 11, 9, 5, 7, 42, TimeSpan.FromHours(-5));

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void TheReportNamesTheVersionTheWindowsEditionAndTheError()
    {
        var text = CrashReportRules.BuildText(new InvalidOperationException("the disk vanished"), new Version(0, 4, 1), Moment, "Microsoft Windows 10.0.26200", "X64");

        Assert.Contains("0.4.1", text);
        Assert.Contains("Microsoft Windows 10.0.26200", text);
        Assert.Contains("X64", text);
        Assert.Contains("2026-12-11 09:05:07 -05:00", text);
        Assert.Contains("InvalidOperationException: the disk vanished", text);
    }

    [Fact]
    public void ReportFileNamesSortByTime() =>
        Assert.True(string.CompareOrdinal(CrashReportRules.FileName(Moment), CrashReportRules.FileName(Moment.AddSeconds(1))) < 0);

    [Fact]
    public void OnlyTheNewestReportsAreKeptAndOtherFilesAreNeverTouched()
    {
        var names = Enumerable.Range(1, 12).Select(day => CrashReportRules.FileName(Moment.AddDays(day))).Append("notes.txt").ToList();

        var toDelete = CrashReportRules.ReportsToDelete(names, keep: 10);

        Assert.Equal(2, toDelete.Count);
        Assert.Contains(CrashReportRules.FileName(Moment.AddDays(1)), toDelete);
        Assert.Contains(CrashReportRules.FileName(Moment.AddDays(2)), toDelete);
        Assert.DoesNotContain("notes.txt", toDelete);
    }

    [Fact]
    public void TheMessageToThePersonSaysWhereTheDetailsWent() =>
        Assert.Contains(@"C:\somewhere\crash.log", CrashReportRules.UserMessage(@"C:\somewhere\crash.log"));

    [Fact]
    public void WritingSavesTheReportAndPrunesOldOnes()
    {
        for (var day = 1; day <= 11; day++)
        {
            CrashLog.Write(_folder, new InvalidOperationException("boom " + day), new Version(0, 4, 1), Moment.AddDays(day), "Windows", "X64");
        }

        var saved = Directory.GetFiles(_folder).Select(Path.GetFileName).ToList();

        Assert.Equal(CrashReportRules.ReportsKept, saved.Count);
        Assert.DoesNotContain(CrashReportRules.FileName(Moment.AddDays(1)), saved);
        Assert.Contains("boom 11", File.ReadAllText(Path.Combine(_folder, CrashReportRules.FileName(Moment.AddDays(11)))));
    }

    [Fact]
    public void WritingRefusesAFolderThatIsReallyALinkToSomewhereElse()
    {
        var elsewhere = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(elsewhere);
        var link = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateSymbolicLink(link, elsewhere);
        try
        {
            var path = CrashLog.Write(link, new InvalidOperationException("boom"), new Version(0, 4, 1), Moment, "Windows", "X64");

            Assert.Null(path);
            Assert.Empty(Directory.GetFiles(elsewhere));
        }
        finally
        {
            Directory.Delete(link);
            Directory.Delete(elsewhere);
        }
    }

    [Fact]
    public void WritingRefusesAReportNameThatLeadsSomewhereElse()
    {
        var elsewhere = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(_folder);
        var target = Path.Combine(elsewhere, "planted.txt");
        File.CreateSymbolicLink(Path.Combine(_folder, CrashReportRules.FileName(Moment)), target);
        try
        {
            var path = CrashLog.Write(_folder, new InvalidOperationException("boom"), new Version(0, 4, 1), Moment, "Windows", "X64");

            Assert.Null(path);
            Assert.False(File.Exists(target));
        }
        finally
        {
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    [Fact]
    public void TheFolderCannotBeSwappedWhileAReportIsBeingWritten()
    {
        var parent = Path.Combine(_folder, "parent");
        var reports = Path.Combine(parent, "reports");
        Directory.CreateDirectory(reports);

        using var report = CrashReportFile.TryCreate(reports, "crash-held.log");

        Assert.NotNull(report);
        Assert.ThrowsAny<Exception>(() => Directory.Move(reports, reports + "-moved"));
        Assert.ThrowsAny<Exception>(() => Directory.Move(parent, parent + "-moved"));
        Assert.ThrowsAny<Exception>(() => Directory.Delete(reports));
    }

    [Fact]
    public void WritingNeverThrowsWhenTheFolderCannotBeUsed()
    {
        var folderThatIsAFile = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(folderThatIsAFile, "in the way");
        try
        {
            Assert.Null(CrashLog.Write(folderThatIsAFile, new InvalidOperationException("boom"), new Version(0, 4, 1), Moment, "Windows", "X64"));
        }
        finally
        {
            File.Delete(folderThatIsAFile);
        }
    }
}
