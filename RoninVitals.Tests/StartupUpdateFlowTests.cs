using RoninVitals.Services;
using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

public class StartupUpdateFlowTests
{
    private static readonly AvailableUpdate Update = new(new Version(0, 4, 0), "https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.0", "Faster checks", "https://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.4.0/a.zip", 70_000_000, new string('a', 64));
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

    private sealed class FakeUpdater : IAppUpdater
    {
        public TimeSpan CheckTakes { get; init; }
        public UpdateCheckResult CheckResult { get; init; } = new(null, null);
        public Func<IProgress<double>, CancellationToken, Task<string>>? Download { get; init; }
        public Action<string>? Install { get; init; }
        public string? InstalledPath { get; private set; }

        public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken)
        {
            if (CheckTakes > TimeSpan.Zero) await Task.Delay(CheckTakes, cancellationToken);
            return CheckResult;
        }

        public Task<string> DownloadAsync(AvailableUpdate update, IProgress<double> progress, CancellationToken cancellationToken) =>
            Download is null ? Task.FromResult("new.exe") : Download(progress, cancellationToken);

        public void InstallAndStartNewVersion(string newExecutablePath)
        {
            Install?.Invoke(newExecutablePath);
            InstalledPath = newExecutablePath;
        }
    }

    private sealed class FakeScreen : IStartupScreen
    {
        public bool WasShown { get; private set; }
        public bool WasClosed { get; private set; }
        public void Show() => WasShown = true;
        public void Close() => WasClosed = true;
    }

    private static (StartupUpdateFlow Flow, FakeScreen Screen, Func<StartupViewModel?> ViewModel) Build(FakeUpdater updater, TimeSpan? showAfter = null)
    {
        var screen = new FakeScreen();
        StartupViewModel? captured = null;
        var flow = new StartupUpdateFlow(updater, viewModel => { captured = viewModel; return screen; }, showAfter ?? Short);
        return (flow, screen, () => captured);
    }

    private static async Task<StartupViewModel> WaitForStageAsync(Func<StartupViewModel?> viewModel, StartupStage stage)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (viewModel() is { } found && found.Stage == stage) return found;
            await Task.Delay(10);
        }

        throw new TimeoutException($"The loading screen never reached {stage}.");
    }

    [Fact]
    public async Task NoUpdateAndAQuickCheckNeverShowsTheLoadingScreen()
    {
        var (flow, screen, _) = Build(new FakeUpdater(), showAfter: TimeSpan.FromSeconds(5));

        Assert.Equal(StartupOutcome.LaunchApp, await flow.RunAsync());
        Assert.False(screen.WasShown);
    }

    [Fact]
    public async Task ASlowCheckShowsTheLoadingScreenAndClosesItWhenThereIsNoUpdate()
    {
        var (flow, screen, _) = Build(new FakeUpdater { CheckTakes = TimeSpan.FromMilliseconds(300) });

        Assert.Equal(StartupOutcome.LaunchApp, await flow.RunAsync());
        Assert.True(screen.WasShown);
        Assert.True(screen.WasClosed);
    }

    [Fact]
    public async Task ACheckThatFailsStillStartsTheAppWithoutAnyNoise()
    {
        var (flow, screen, _) = Build(new FakeUpdater { CheckResult = new UpdateCheckResult(null, "offline") }, showAfter: TimeSpan.FromSeconds(5));

        Assert.Equal(StartupOutcome.LaunchApp, await flow.RunAsync());
        Assert.False(screen.WasShown);
    }

    [Fact]
    public async Task AnAvailableUpdateIsOfferedAndNotNowStartsTheAppWithoutDownloading()
    {
        var updater = new FakeUpdater { CheckResult = new UpdateCheckResult(Update, null), Download = (_, _) => throw new InvalidOperationException("must not download") };
        var (flow, screen, viewModel) = Build(updater);

        var run = flow.RunAsync();
        var offered = await WaitForStageAsync(viewModel, StartupStage.UpdateAvailable);
        Assert.Contains("0.4.0", offered.Headline);
        Assert.Equal("Not now", offered.DeclineLabel);
        offered.DeclineCommand.Execute(null);

        Assert.Equal(StartupOutcome.LaunchApp, await run);
        Assert.True(screen.WasClosed);
        Assert.Null(updater.InstalledPath);
    }

    [Fact]
    public async Task UpdateNowDownloadsInstallsAndAsksTheAppToRestart()
    {
        var updater = new FakeUpdater
        {
            CheckResult = new UpdateCheckResult(Update, null),
            Download = (progress, _) => { progress.Report(1); return Task.FromResult("verified-new.exe"); },
        };
        var (flow, _, viewModel) = Build(updater);

        var run = flow.RunAsync();
        (await WaitForStageAsync(viewModel, StartupStage.UpdateAvailable)).UpdateNowCommand.Execute(null);

        Assert.Equal(StartupOutcome.Restarting, await run);
        Assert.Equal("verified-new.exe", updater.InstalledPath);
    }

    [Fact]
    public async Task TheRunningVersionsNotesFromTheCheckAreKeptForTheWhatsNewScreen()
    {
        var updater = new FakeUpdater { CheckResult = new UpdateCheckResult(null, null, "Notes of this version") };
        var (flow, _, _) = Build(updater, showAfter: TimeSpan.FromSeconds(5));

        await flow.RunAsync();

        Assert.Equal("Notes of this version", flow.RunningVersionNotes);
    }

    [Fact]
    public async Task NoNotesAreKeptWhenTheCheckDidNotFinish()
    {
        var (flow, _, _) = Build(new FakeUpdater { CheckResult = new UpdateCheckResult(null, "offline") }, showAfter: TimeSpan.FromSeconds(5));

        await flow.RunAsync();

        Assert.Null(flow.RunningVersionNotes);
    }

    [Fact]
    public async Task CancelDuringTheDownloadStartsTheAppWithoutInstalling()
    {
        var updater = new FakeUpdater
        {
            CheckResult = new UpdateCheckResult(Update, null),
            Download = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return "never.exe"; },
        };
        var (flow, screen, viewModel) = Build(updater);

        var run = flow.RunAsync();
        (await WaitForStageAsync(viewModel, StartupStage.UpdateAvailable)).UpdateNowCommand.Execute(null);
        var downloading = await WaitForStageAsync(viewModel, StartupStage.Downloading);
        Assert.Equal("Cancel", downloading.DeclineLabel);
        downloading.DeclineCommand.Execute(null);

        Assert.Equal(StartupOutcome.LaunchApp, await run);
        Assert.True(screen.WasClosed);
        Assert.Null(updater.InstalledPath);
    }

    [Fact]
    public async Task ADownloadThatFailsShowsTheReasonAndContinuesIntoTheCurrentVersion()
    {
        var updater = new FakeUpdater
        {
            CheckResult = new UpdateCheckResult(Update, null),
            Download = (_, _) => throw new UpdateException("The download didn't match its checksum."),
        };
        var (flow, screen, viewModel) = Build(updater);

        var run = flow.RunAsync();
        (await WaitForStageAsync(viewModel, StartupStage.UpdateAvailable)).UpdateNowCommand.Execute(null);
        var failed = await WaitForStageAsync(viewModel, StartupStage.Failed);
        Assert.Contains("checksum", failed.Detail);
        Assert.Equal("Continue", failed.DeclineLabel);
        failed.DeclineCommand.Execute(null);

        Assert.Equal(StartupOutcome.LaunchApp, await run);
        Assert.True(screen.WasClosed);
        Assert.Null(updater.InstalledPath);
    }

    [Fact]
    public async Task AnInstallThatFailsKeepsTheCurrentVersionAndSaysSo()
    {
        var updater = new FakeUpdater
        {
            CheckResult = new UpdateCheckResult(Update, null),
            Install = _ => throw new UpdateException("The new version couldn't be started, so the current version was kept."),
        };
        var (flow, _, viewModel) = Build(updater);

        var run = flow.RunAsync();
        (await WaitForStageAsync(viewModel, StartupStage.UpdateAvailable)).UpdateNowCommand.Execute(null);
        var failed = await WaitForStageAsync(viewModel, StartupStage.Failed);
        Assert.Contains("current version was kept", failed.Detail);
        failed.DeclineCommand.Execute(null);

        Assert.Equal(StartupOutcome.LaunchApp, await run);
    }
}

public class StartupViewModelTests
{
    private static readonly AvailableUpdate Update = new(new Version(0, 4, 0), "https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.0", "## New\n* Faster", "https://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.4.0/a.zip", 73_400_320, new string('a', 64));

    [Fact]
    public void ItStartsByCheckingWithNoButtons()
    {
        var viewModel = new StartupViewModel();

        Assert.True(viewModel.IsIndeterminate);
        Assert.False(viewModel.ShowUpdateNow);
        Assert.False(viewModel.ShowDecline);
    }

    [Fact]
    public void OfferingAnUpdateShowsBothButtonsTheNotesTheSizeAndTheReleaseLink()
    {
        var viewModel = new StartupViewModel();

        viewModel.OfferUpdate(Update);

        Assert.True(viewModel.ShowUpdateNow);
        Assert.True(viewModel.ShowDecline);
        Assert.True(viewModel.ShowReleaseLink);
        Assert.Contains("0.4.0", viewModel.Headline);
        Assert.Contains("Faster", viewModel.Detail);
        Assert.Contains("70 MB", viewModel.Detail);
    }

    [Fact]
    public void DownloadingShowsPercentageAndAClampedBar()
    {
        var viewModel = new StartupViewModel();
        viewModel.BeginDownload(Update);

        viewModel.ReportProgress(0.426);
        Assert.Equal("42%", viewModel.Detail);
        Assert.False(viewModel.IsIndeterminate);

        viewModel.ReportProgress(7);
        Assert.Equal(1, viewModel.Progress);
    }

    [Fact]
    public void InstallingHidesEveryButtonSoTheSwapCantBeInterrupted()
    {
        var viewModel = new StartupViewModel();
        viewModel.BeginInstall(Update);

        Assert.False(viewModel.ShowUpdateNow);
        Assert.False(viewModel.ShowDecline);
        Assert.True(viewModel.IsIndeterminate);
    }

    [Fact]
    public async Task AskingForTheNextChoiceDropsAnEarlierUnansweredWait()
    {
        var viewModel = new StartupViewModel();
        var first = viewModel.NextChoiceAsync();
        var second = viewModel.NextChoiceAsync();

        viewModel.UpdateNowCommand.Execute(null);

        Assert.True(first.IsCanceled);
        Assert.Equal(StartupChoice.UpdateNow, await second);
    }
}
