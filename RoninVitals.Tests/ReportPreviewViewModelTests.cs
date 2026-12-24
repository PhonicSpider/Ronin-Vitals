using System.IO;
using RoninVitals.Services;
using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>The in-app report window. Shares ReportService's settable folder, so it runs one at a time.</summary>
[Collection(ReportServiceCollection.Name)]
public sealed class ReportPreviewViewModelTests : IDisposable
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 10, 30, 15, 42, 7, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "RoninVitalsPreviewTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _originalFolder = ReportService.ReportsFolder;

    public ReportPreviewViewModelTests() => ReportService.ReportsFolder = _folder;

    public void Dispose()
    {
        ReportService.ReportsFolder = _originalFolder;
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A preview whose Save dialog answers with <paramref name="pick"/>; by default the suggested name in the suggested folder.</summary>
    private static ReportPreviewViewModel MakePreview(Func<string, string, string?>? pick = null) =>
        new("Security report", "<html>what was found</html>", CreatedAt)
        {
            ChoosePath = pick ?? ((name, folder) =>
            {
                Directory.CreateDirectory(folder);
                return Path.Combine(folder, name);
            }),
        };

    [Fact]
    public void APortableCopy_OffersItsOwnDrive_AnInstalledOneTheUsualFolder()
    {
        var app = Path.Combine(_folder, "app");
        Directory.CreateDirectory(app);
        Assert.Null(PortableCopy.DataFolder(app));

        File.WriteAllText(Path.Combine(app, "portable.txt"), "");

        Assert.Equal(Path.Combine(app, "Data"), PortableCopy.DataFolder(app));
    }

    [Fact]
    public void ShowingTheReport_SavesNothing()
    {
        _ = MakePreview();

        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void ItStartsWithTheSaveButtonReady()
    {
        var preview = MakePreview();

        Assert.Equal("Save this Report", preview.SaveButtonLabel);
        Assert.True(preview.SaveCommand.CanExecute(null));
        Assert.False(preview.HasStatusMessage);
    }

    [Fact]
    public async Task Save_WritesTheSameHtmlThatIsOnScreen()
    {
        var preview = MakePreview();

        await preview.SaveCommand.ExecuteAsync(null);

        var file = Assert.Single(Directory.GetFiles(_folder, "*.html"));
        Assert.Equal("<html>what was found</html>", File.ReadAllText(file));
        Assert.Equal("RoninVitals-security-report-2026-10-30-154207.html", Path.GetFileName(file));
    }

    [Fact]
    public async Task Save_OffersTheDatedNameInTheReportsFolder()
    {
        var asked = new List<(string Name, string Folder)>();
        var preview = MakePreview((name, folder) =>
        {
            asked.Add((name, folder));
            return null;
        });

        await preview.SaveCommand.ExecuteAsync(null);

        Assert.Equal(("RoninVitals-security-report-2026-10-30-154207.html", _folder), Assert.Single(asked));
    }

    [Fact]
    public async Task Save_WritesWhereThePersonPicked_ReplacingWhatTheyAgreedToReplace()
    {
        Directory.CreateDirectory(_folder);
        var picked = Path.Combine(_folder, "picked.html");
        File.WriteAllText(picked, "old");
        var preview = MakePreview((_, _) => picked);

        await preview.SaveCommand.ExecuteAsync(null);

        Assert.Equal("<html>what was found</html>", File.ReadAllText(picked));
        Assert.Equal(picked, Assert.Single(Directory.GetFiles(_folder)));
        Assert.Equal($"Saved to {picked}", preview.StatusMessage);
    }

    [Fact]
    public async Task Save_Cancelled_SavesNothing()
    {
        var preview = MakePreview((_, _) => null);

        await preview.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Nothing was saved.", preview.StatusMessage);
        Assert.False(Directory.Exists(_folder));
    }

    /// <summary>The button stays usable, so a copy can also go somewhere else.</summary>
    [Fact]
    public async Task Save_CanBeUsedAgain()
    {
        var preview = MakePreview();
        await preview.SaveCommand.ExecuteAsync(null);

        Assert.True(preview.SaveCommand.CanExecute(null));
        Assert.Equal("Save this Report", preview.SaveButtonLabel);
    }

    [Fact]
    public async Task Save_SaysSoWhenThePlaceCannotBeWritten_AndLetsTheUserTryAgain()
    {
        var preview = MakePreview((name, _) => Path.Combine(_folder, "no-such-folder", name));

        await preview.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("Couldn't save the report:", preview.StatusMessage);
        Assert.True(preview.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Save_ClearsTheOldErrorOnceItWorks()
    {
        var works = false;
        var preview = MakePreview((name, folder) =>
        {
            Directory.CreateDirectory(folder);
            return works ? Path.Combine(folder, name) : Path.Combine(folder, "no-such-folder", name);
        });
        await preview.SaveCommand.ExecuteAsync(null);
        works = true;

        await preview.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("Saved to ", preview.StatusMessage);
    }

    [Fact]
    public void GoBack_ClosesTheWindowAndSavesNothing()
    {
        var preview = MakePreview();
        var closed = 0;
        preview.CloseRequested += (_, _) => closed++;

        preview.CloseCommand.Execute(null);

        Assert.Equal(1, closed);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void ItKeepsTheTitleAndHtmlForTheWindowToShow()
    {
        var preview = MakePreview();

        Assert.Equal("Security report", preview.Title);
        Assert.Equal("<html>what was found</html>", preview.Html);
    }
}
