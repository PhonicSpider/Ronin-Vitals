using RoninVitals.Models;
using RoninVitals.Services;
using RoninVitals.ViewModels;

namespace RoninVitals.Tests;

public class SettingsAndDocumentsTests
{
    private static SettingsItem FileCheck(SettingsViewModel settings) =>
        settings.Sections.Single(section => section.Title == "Maintenance").Items.Single(item => item.Title == "Check and repair files");

    [Fact]
    public void TheFileCheckRunsFromSettings()
    {
        var ran = false;
        var item = FileCheck(new SettingsViewModel(() => { }, () => ran = true));

        item.Command!.Execute(null);

        Assert.True(item.IsAvailable);
        Assert.True(ran);
    }

    [Fact]
    public void ACopyWithNoFileListSaysWhyItCannotCheck()
    {
        var item = FileCheck(new SettingsViewModel(() => { }));

        Assert.False(item.IsAvailable);
        Assert.Contains("single program file", item.Description);
    }

    [Fact]
    public void HomeOpensSettingsAndDocumentsAndShowsTheVersion()
    {
        var opened = new List<string>();
        var home = new HomeViewModel(_ => { }, () => { }, openSettings: () => opened.Add("settings"), openDocuments: () => opened.Add("documents"));

        home.OpenSettingsCommand.Execute(null);
        home.OpenDocumentsCommand.Execute(null);

        Assert.Equal(["settings", "documents"], opened);
        Assert.Matches(@"^v\d+\.\d+\.\d+$", home.VersionText);
    }

    private static IEnumerable<Document> EveryDocument() => Documents.All().SelectMany(category => category.Documents);

    [Fact]
    public void EveryCategoryHasPagesAndEveryPageIsComplete()
    {
        Assert.All(Documents.All(), category => Assert.NotEmpty(category.Documents));
        Assert.All(EveryDocument(), document =>
        {
            var html = document.Html;
            Assert.False(string.IsNullOrWhiteSpace(document.Title), document.Id);
            Assert.DoesNotContain("<!--", html);
            Assert.DoesNotContain("src=\"img:", html);
            Assert.DoesNotContain("<script", html);
            Assert.DoesNotContain("http://", html);
            Assert.DoesNotContain("https://", html);
            Assert.DoesNotContain("\u2014", html);
        });
    }

    [Fact]
    public void EveryHowToPageHasAWorkedExample()
    {
        // The two lists generated from the app's own catalogs are reference pages, not how-tos.
        var howTos = EveryDocument().Where(document => document.Id is not ("02-security-checks" or "03-what-vitals-changes"));

        Assert.All(howTos, document => Assert.Contains("<h2>Worked example</h2>", document.Html));
    }

    [Fact]
    public void EveryPageFileIsInACategory()
    {
        var files = typeof(Documents).Assembly.GetManifestResourceNames().Count(name => name.StartsWith("docs/", StringComparison.Ordinal));

        Assert.Equal(files, EveryDocument().Count());
    }

    [Fact]
    public void TheAboutPagesNameEverySecurityCheckAndDebloatItem()
    {
        var pages = EveryDocument().ToDictionary(document => document.Id, document => System.Net.WebUtility.HtmlDecode(document.Html));
        var checks = VitalsCatalog.GetSection(SectionKey.Security).Symptoms.SelectMany(symptom => symptom.Checks);

        Assert.All(checks, check => Assert.Contains(check.Label, pages["02-security-checks"]));
        Assert.All(DebloatCatalog.Items, item => Assert.Contains(item.Name, pages["03-what-vitals-changes"]));
    }
}
