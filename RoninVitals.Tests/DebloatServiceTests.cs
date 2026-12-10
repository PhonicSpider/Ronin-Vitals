using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class DebloatServiceTests
{
    private static readonly RegistrySetting Ink = new(RegistryRoot.CurrentUser, @"Software\Test\Typing", "Ink", 1, 0);
    private static readonly RegistrySetting Text = new(RegistryRoot.CurrentUser, @"Software\Test\Typing", "Text", 1, 0);
    private static readonly RegistrySetting Telemetry = new(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Test", "AllowTelemetry", 1, null)
    {
        AlsoOffValues = [0],
        UserChoiceKeyPath = @"SOFTWARE\Test\UserChoice",
    };

    private readonly FakeDebloatMachine _machine = new();
    private readonly DebloatService _service;

    public DebloatServiceTests() => _service = new DebloatService(_machine);

    private static DebloatItem SettingItem(params RegistrySetting[] settings) => new()
    {
        Id = "test.setting", Group = DebloatGroup.Privacy, Name = "Typing data",
        Description = "What it is.", WhatYouLose = "What goes.", Settings = settings,
    };

    private static DebloatItem AppItem(params string[] packageNames) => new()
    {
        Id = "test.app", Group = DebloatGroup.AppsAndGames, Name = "King games",
        Description = "What it is.", WhatYouLose = "What goes.", PackageNames = packageNames,
    };

    [Fact]
    public void AnUntouchedSetting_IsStillOn() =>
        Assert.Equal(DebloatState.Present, _service.ReadState(SettingItem(Ink), installedApps: null));

    [Fact]
    public void ASettingItem_IsDoneOnlyWhenEveryValueIsOff()
    {
        _machine.Set(Ink, 1);
        Assert.Equal(DebloatState.Present, _service.ReadState(SettingItem(Ink, Text), null));

        _machine.Set(Text, 1);
        Assert.Equal(DebloatState.Done, _service.ReadState(SettingItem(Ink, Text), null));
    }

    [Fact]
    public void AStricterValue_AlsoCountsAsOff()
    {
        _machine.Set(Telemetry, 0);

        Assert.Equal(DebloatState.Done, _service.ReadState(SettingItem(Telemetry), null));
    }

    [Fact]
    public void ThePersonsOwnChoiceInSettings_CountsAsOff_ButIsNotOursToTurnBackOn()
    {
        _machine.WriteValue(RegistryRoot.LocalMachine, Telemetry.UserChoiceKeyPath!, Telemetry.ValueName, 1);

        Assert.Equal(DebloatState.Done, _service.ReadState(SettingItem(Telemetry), null));
        Assert.False(_service.CanTurnBackOn(SettingItem(Telemetry)));
    }

    [Fact]
    public void AValueThatIsOffWhenMissing_ReadsAsDone()
    {
        var speech = Ink with { MissingMeansOff = true };

        Assert.Equal(DebloatState.Done, _service.ReadState(SettingItem(speech), null));
        Assert.False(_service.CanTurnBackOn(SettingItem(speech)));
    }

    [Fact]
    public void AFeatureNewerThanThisWindows_IsNotOnThisPc()
    {
        _machine.WindowsBuild = 19045;

        Assert.Equal(DebloatState.NotOnThisPc, _service.ReadState(SettingItem(Ink) with { MinimumBuild = 26100 }, null));
    }

    [Fact]
    public void AnApp_IsPresentWhenInstalled_AndDoneWhenNot()
    {
        Assert.Equal(DebloatState.Present, _service.ReadState(AppItem("Microsoft.BingNews"), ["Microsoft.BingNews"]));
        Assert.Equal(DebloatState.Done, _service.ReadState(AppItem("Microsoft.BingNews"), ["Microsoft.BingWeather"]));
    }

    [Fact]
    public void AWildcardName_MatchesThatPublisherOnly()
    {
        Assert.True(DebloatService.MatchesAny("king.com.CandyCrushSaga", ["king.com.*"]));
        Assert.False(DebloatService.MatchesAny("kingdom.Builder", ["king.com.*"]));
    }

    [Fact]
    public void WhenTheAppListCannotBeRead_TheStateIsUnknown() =>
        Assert.Equal(DebloatState.Unknown, _service.ReadState(AppItem("Microsoft.BingNews"), installedApps: null));

    [Fact]
    public async Task SwitchingOff_WritesEveryValue_AndUndoPutsThingsBackAsTheyWere()
    {
        _machine.Set(Ink, 0);
        var change = _service.CreateChange(SettingItem(Ink, Text));

        Assert.True(await change.Apply());
        Assert.Equal(1, _machine.Get(Ink));
        Assert.Equal(1, _machine.Get(Text));

        Assert.True(await change.Undo!());
        Assert.Equal(0, _machine.Get(Ink));
        Assert.Null(_machine.Get(Text)); // it didn't exist before, so it is removed again
    }

    [Fact]
    public async Task AHalfFinishedChange_IsRolledBack_AndSaysWhichItemFailed()
    {
        _machine.ProtectedValueName = Text.ValueName;
        var change = _service.CreateChange(SettingItem(Ink, Text));

        var failure = await Assert.ThrowsAsync<FixDeclinedException>(change.Apply);

        Assert.Contains("Typing data", failure.Message);
        Assert.Null(_machine.Get(Ink));
    }

    [Fact]
    public async Task SwitchingOffSomethingAlreadyOff_WritesNothing_AndKeepsTheStricterValue()
    {
        _machine.Set(Telemetry, 0);
        var writesBefore = _machine.WriteCount;

        Assert.True(await _service.CreateChange(SettingItem(Telemetry)).Apply());

        Assert.Equal(writesBefore, _machine.WriteCount);
        Assert.Equal(0, _machine.Get(Telemetry));
    }

    [Fact]
    public async Task RemovingAnAppThatIsAlreadyGone_Succeeds() =>
        Assert.True(await _service.CreateChange(AppItem("Microsoft.BingNews")).Apply());

    [Fact]
    public async Task RemovingAnApp_UninstallsIt_AndHasNoUndo()
    {
        _machine.InstalledApps.AddRange(["king.com.CandyCrushSaga", "Microsoft.BingWeather"]);
        var change = _service.CreateChange(AppItem("king.com.*"));

        Assert.True(await change.Apply());
        Assert.Equal(["Microsoft.BingWeather"], _machine.InstalledApps);
        Assert.Null(change.Undo);
    }

    [Fact]
    public async Task AFailedRemoval_NamesTheAppAndTheReason()
    {
        _machine.InstalledApps.Add("king.com.CandyCrushSaga");
        _machine.RemovalFails = true;

        var failure = await Assert.ThrowsAsync<FixDeclinedException>(_service.CreateChange(AppItem("king.com.*")).Apply);

        Assert.Contains("King games", failure.Message);
        Assert.Contains("Deployment failed.", failure.Message);
    }

    [Fact]
    public async Task TurningBackOn_RestoresTheWindowsDefaults_AndCanItselfBeUndone()
    {
        _machine.Set(Ink, 1);
        _machine.Set(Telemetry, 1);
        var item = SettingItem(Ink, Telemetry);
        Assert.True(_service.CanTurnBackOn(item));
        var restore = _service.CreateRestore(item);

        Assert.True(await restore.Apply());
        Assert.Equal(0, _machine.Get(Ink));
        Assert.Null(_machine.Get(Telemetry));

        Assert.True(await restore.Undo!());
        Assert.Equal(1, _machine.Get(Ink));
        Assert.Equal(1, _machine.Get(Telemetry));
    }
}
