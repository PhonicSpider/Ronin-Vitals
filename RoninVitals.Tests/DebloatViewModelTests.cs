using RoninVitals.Models;
using RoninVitals.Services;
using RoninVitals.ViewModels;

namespace RoninVitals.Tests;

public class DebloatViewModelTests
{
    private static readonly RegistrySetting AdvertisingId = new(RegistryRoot.CurrentUser, @"Software\Test\Ads", "Enabled", 0, 1);
    private static readonly RegistrySetting Widgets = new(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Test", "AllowWidgets", 0, null);

    private static readonly DebloatItem[] Items =
    [
        new() { Id = "app.games", Group = DebloatGroup.AppsAndGames, Name = "Game pack", Description = "Games.", WhatYouLose = "The games.", PackageNames = ["Test.Games"] },
        new() { Id = "privacy.ads", Group = DebloatGroup.Privacy, Name = "Advertising ID", Description = "Ads.", WhatYouLose = "Nothing.", Settings = [AdvertisingId] },
        new() { Id = "speed.widgets", Group = DebloatGroup.SpeedAndBackground, Name = "Widgets", Description = "Panel.", WhatYouLose = "The panel.", Settings = [Widgets] },
    ];

    private readonly FakeDebloatMachine _machine = new();
    private readonly List<ActionLogEntry> _log = [];
    private readonly List<string> _opened = [];
    private RestorePointResult _restorePoint = new(RestorePointOutcome.Created, "A System Restore point was created.");
    private int _restorePoints;

    public DebloatViewModelTests() => _machine.InstalledApps.Add("Test.Games");

    private string? _earlierPointNotice;

    private DebloatViewModel Create() => new(
        navigateHome: () => { },
        service: new DebloatService(_machine),
        items: Items,
        createRestorePoint: _ =>
        {
            _restorePoints++;
            return Task.FromResult(_restorePoint);
        },
        record: _log.Add,
        open: _opened.Add,
        describeRecentRestorePoint: () => Task.FromResult(_earlierPointNotice));

    private async Task<DebloatViewModel> LoadedAsync()
    {
        var viewModel = Create();
        await viewModel.LoadAsync();
        return viewModel;
    }

    private static DebloatRowViewModel Row(DebloatViewModel viewModel, string id) => viewModel.Rows.Single(row => row.Item.Id == id);

    [Fact]
    public void BeforeLoading_EveryLineSaysChecking_AndNothingCanBeTicked()
    {
        var viewModel = Create();

        Assert.All(viewModel.Rows, row =>
        {
            Assert.Equal("Checking…", row.StateText);
            Assert.False(row.CanSelect);
        });
    }

    [Fact]
    public async Task Loading_ShowsEachState_AndTicksNothing()
    {
        var viewModel = await LoadedAsync();

        Assert.Equal("Installed", Row(viewModel, "app.games").StateText);
        Assert.Equal("On", Row(viewModel, "privacy.ads").StateText);
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.CanReview);
    }

    [Fact]
    public async Task AnAppAlreadyRemoved_CannotBeTicked_ButCanBeReinstalled()
    {
        _machine.InstalledApps.Clear();
        var viewModel = await LoadedAsync();
        var row = Row(viewModel, "app.games");

        row.IsSelected = true;
        viewModel.ReinstallCommand.Execute(row);

        Assert.Equal("Not installed", row.StateText);
        Assert.False(row.IsSelected);
        Assert.StartsWith("ms-windows-store://search/?query=Game", Assert.Single(_opened));
    }

    [Fact]
    public async Task Reviewing_ShowsTheEarlierRestorePointNoticeBeforeAnythingIsApproved()
    {
        _earlierPointNotice = "Windows' last restore point was made about 3 hours ago.";
        var viewModel = await LoadedAsync();
        Row(viewModel, "privacy.ads").IsSelected = true;

        await viewModel.ReviewCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsReviewing);
        Assert.True(viewModel.HasEarlierRestorePointNotice);
        Assert.Equal(_earlierPointNotice, viewModel.EarlierRestorePointNotice);
        Assert.Equal(0, _restorePoints);
    }

    [Fact]
    public async Task Reviewing_ShowsNoNoticeWhenANewRestorePointCanBeMade()
    {
        _earlierPointNotice = null;
        var viewModel = await LoadedAsync();
        Row(viewModel, "privacy.ads").IsSelected = true;

        await viewModel.ReviewCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasEarlierRestorePointNotice);
    }

    [Fact]
    public async Task Reviewing_ListsOnlyTickedItems_AndChangesNothing()
    {
        var viewModel = await LoadedAsync();
        Row(viewModel, "privacy.ads").IsSelected = true;

        await viewModel.ReviewCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsReviewing);
        Assert.Equal("privacy.ads", Assert.Single(viewModel.ReviewRows).Item.Id);
        Assert.Equal(0, _machine.WriteCount);
        Assert.Equal(0, _restorePoints);
    }

    [Fact]
    public async Task Applying_MakesOneRestorePoint_ChangesTheTickedItems_AndUpdatesTheLines()
    {
        var viewModel = await LoadedAsync();
        Row(viewModel, "app.games").IsSelected = true;
        Row(viewModel, "privacy.ads").IsSelected = true;

        await viewModel.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(1, _restorePoints);
        Assert.Empty(_machine.InstalledApps);
        Assert.Equal("Not installed", Row(viewModel, "app.games").StateText);
        Assert.Equal("Off", Row(viewModel, "privacy.ads").StateText);
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.StartsWith("2 changes made", viewModel.ResultMessage);
        Assert.Equal(2, _log.Count);
    }

    [Fact]
    public async Task SomethingRemovedElsewhereSinceLoading_IsSkippedWithoutAnError()
    {
        var viewModel = await LoadedAsync();
        Row(viewModel, "app.games").IsSelected = true;
        _machine.InstalledApps.Clear();

        await viewModel.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(0, _restorePoints);
        Assert.Contains("already done", viewModel.ResultMessage);
        Assert.DoesNotContain("Couldn't", viewModel.ResultMessage);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task WithSystemRestoreOff_NothingChanges_AndTheTicksStay()
    {
        _restorePoint = new(RestorePointOutcome.SystemRestoreDisabled, "System Restore is turned off.");
        var viewModel = await LoadedAsync();
        Row(viewModel, "privacy.ads").IsSelected = true;

        await viewModel.ApplyCommand.ExecuteAsync(null);
        viewModel.OpenSystemProtectionCommand.Execute(null);

        Assert.True(viewModel.NeedsSystemRestore);
        Assert.Equal(0, _machine.WriteCount);
        Assert.True(Row(viewModel, "privacy.ads").IsSelected);
        Assert.Equal("SystemPropertiesProtection.exe", Assert.Single(_opened));
    }

    [Fact]
    public async Task UndoFromTheActionLog_UpdatesTheLine()
    {
        var viewModel = await LoadedAsync();
        Row(viewModel, "privacy.ads").IsSelected = true;
        await viewModel.ApplyCommand.ExecuteAsync(null);

        Assert.True(await Assert.Single(_log).UndoAsync());

        Assert.Equal("On", Row(viewModel, "privacy.ads").StateText);
    }

    [Fact]
    public async Task TurnBackOn_NeedsNoRestorePoint_AndIsLogged()
    {
        _machine.Set(AdvertisingId, 0);
        var viewModel = await LoadedAsync();
        var row = Row(viewModel, "privacy.ads");
        Assert.True(row.CanTurnBackOn);

        await viewModel.TurnBackOnCommand.ExecuteAsync(row);

        Assert.Equal(1, _machine.Get(AdvertisingId));
        Assert.Equal("On", row.StateText);
        Assert.Equal(0, _restorePoints);
        Assert.Single(_log);
    }

    [Fact]
    public async Task UnderAnotherAdministratorAccount_PersonalItemsAreLocked()
    {
        _machine.OtherSignedInUser = "Sam";
        var viewModel = await LoadedAsync();

        Assert.Contains("Sam", viewModel.AccountWarning);
        Assert.False(Row(viewModel, "app.games").CanSelect);
        Assert.False(Row(viewModel, "privacy.ads").CanSelect);
        Assert.True(Row(viewModel, "speed.widgets").CanSelect);
    }

    [Fact]
    public async Task AnUnreadableAppList_LeavesTheSettingsUsable()
    {
        _machine.AppListFails = true;

        var viewModel = await LoadedAsync();

        Assert.Equal("Couldn't check", Row(viewModel, "app.games").StateText);
        Assert.False(Row(viewModel, "app.games").CanSelect);
        Assert.True(Row(viewModel, "privacy.ads").CanSelect);
    }
}
