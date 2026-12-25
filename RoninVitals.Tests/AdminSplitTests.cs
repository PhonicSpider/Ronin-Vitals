using System.IO;
using System.Xml.Linq;
using RoninVitals.Models;
using RoninVitals.Services;
using RoninVitals.Services.Admin;
using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

public class AdminSplitTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("admin-split-tests").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string File_(string name) => Path.Combine(_folder, name);

    [Fact]
    public void StartAsAdministratorIsOffUntilTurnedOnAndIsRemembered()
    {
        var store = new AppSettingsStore(File_("settings.json"));
        var settings = new SettingsViewModel(() => { }, settings: store);
        var item = settings.Sections.Single(s => s.Title == "Administrator").Items[0];
        Assert.False(store.Load().StartAsAdministrator);

        item.Command!.Execute(null);

        Assert.True(store.Load().StartAsAdministrator);
        Assert.Equal("Turn off", settings.Sections.Single(s => s.Title == "Administrator").Items[0].ButtonText);
    }

    [Fact]
    public void ASettingThatCannotBeSavedSaysWhy()
    {
        var settings = new SettingsViewModel(() => { }, settings: new AppSettingsStore(_folder));

        settings.Sections.Single(s => s.Title == "Administrator").Items[0].Command!.Execute(null);

        Assert.Contains("not", settings.Message);
    }

    [Fact]
    public void ADamagedSettingsFileReadsAsTheDefaults()
    {
        File.WriteAllText(File_("settings.json"), "not json");

        Assert.False(new AppSettingsStore(File_("settings.json")).Load().StartAsAdministrator);
    }

    [Fact]
    public void WhenTheSharedLogCannotBeWrittenTheEntryGoesToThePersonsOwn()
    {
        var shared = File_("shared.jsonl");
        new ActionLogStore(shared).Append(new ActionLogEntry { Description = "older", Note = "", Timestamp = DateTime.Now.AddHours(-1) });
        File.SetAttributes(shared, FileAttributes.ReadOnly);
        var store = new ActionLogStore(shared, ownPath: File_("own.jsonl"));

        try
        {
            Assert.True(store.Append(new ActionLogEntry { Description = "newer", Note = "", Timestamp = DateTime.Now }));
            Assert.Equal(["older", "newer"], store.LoadRecent().Select(entry => entry.Description));
        }
        finally
        {
            File.SetAttributes(shared, FileAttributes.Normal);
        }
    }

    [Fact]
    public void TheAppAndLauncherRunAsThePersonAndOnlyTheHelperAsksForAdmin()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "RoninVitals.sln"))) root = root.Parent!;
        string Level(string project) => XDocument.Load(Path.Combine(root.FullName, project, "app.manifest"))
            .Descendants().Single(e => e.Name.LocalName == "requestedExecutionLevel").Attribute("level")!.Value;

        Assert.Equal("asInvoker", Level("RoninVitals"));
        Assert.Equal("asInvoker", Level("RoninVitals.Launcher"));
        Assert.Equal("requireAdministrator", Level("RoninVitals.Admin"));
    }

    [Fact]
    public void ThePromptJobIsOnTheListAndTakesNoValue()
    {
        var jobs = AdminJobs.ForThisPc();

        Assert.Equal(0, jobs.Run(new(AdminJobs.Confirm), _ => { }, default).Reply.ExitCode);
        Assert.Equal(AdminJobs.ValueRefused, jobs.Run(new(AdminJobs.Confirm, "x"), _ => { }, default).Reply.Error);
    }
}
