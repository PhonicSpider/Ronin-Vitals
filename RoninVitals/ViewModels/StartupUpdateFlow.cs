using System.Diagnostics;
using System.IO;
using System.Net.Http;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

public enum StartupOutcome { LaunchApp, Restarting }

/// <summary>The loading screen, behind an interface so the flow can be tested without opening a window.</summary>
public interface IStartupScreen
{
    void Show();
    void Close();
}

/// <summary>
/// What happens before the main window opens: look for a newer version, and only if that takes a moment or finds one, show the loading
/// screen. An update is never downloaded or installed without the person pressing Update now, and any failure still starts the app.
/// </summary>
public sealed class StartupUpdateFlow(IAppUpdater updater, Func<StartupViewModel, IStartupScreen> createScreen, TimeSpan showScreenAfter)
{
    /// <summary>The running version's release notes, when the update check received them. Set once RunAsync has looked.</summary>
    public string? RunningVersionNotes { get; private set; }

    public async Task<StartupOutcome> RunAsync(CancellationToken cancellationToken = default)
    {
        var viewModel = new StartupViewModel();
        IStartupScreen? screen = null;

        IStartupScreen OpenScreen() => screen ??= Open(createScreen, viewModel);

        var check = updater.CheckAsync(cancellationToken);
        if (await Task.WhenAny(check, Task.Delay(showScreenAfter, cancellationToken)) != check) OpenScreen();

        var result = await check;
        RunningVersionNotes = result.RunningVersionNotes;
        if (result.Problem is not null) Trace.TraceInformation($"Update check didn't finish: {result.Problem}");
        if (result.Update is not { } update)
        {
            screen?.Close();
            return StartupOutcome.LaunchApp;
        }

        OpenScreen();
        viewModel.OfferUpdate(update);
        if (await viewModel.NextChoiceAsync() != StartupChoice.UpdateNow)
        {
            screen!.Close();
            return StartupOutcome.LaunchApp;
        }

        var outcome = await DownloadAndInstallAsync(update, viewModel, cancellationToken);
        if (outcome == StartupOutcome.LaunchApp) screen!.Close();
        return outcome;
    }

    private async Task<StartupOutcome> DownloadAndInstallAsync(AvailableUpdate update, StartupViewModel viewModel, CancellationToken cancellationToken)
    {
        using var download = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        viewModel.BeginDownload(update);
        var cancelPressed = viewModel.NextChoiceAsync();
        _ = cancelPressed.ContinueWith(_ => CancelDownload(download), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);

        string newExecutablePath;
        try
        {
            newExecutablePath = await updater.DownloadAsync(update, new Progress<double>(viewModel.ReportProgress), download.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return StartupOutcome.LaunchApp; // the person pressed Cancel
        }
        catch (Exception exception) when (exception is UpdateException or HttpRequestException or IOException or UnauthorizedAccessException)
        {
            return await ReportFailureAsync(viewModel, exception);
        }

        try
        {
            viewModel.BeginInstall(update);
            updater.InstallAndStartNewVersion(newExecutablePath);
            return StartupOutcome.Restarting;
        }
        catch (Exception exception) when (exception is UpdateException or IOException or UnauthorizedAccessException)
        {
            return await ReportFailureAsync(viewModel, exception);
        }
    }

    /// <summary>A Cancel press can land just as the download ends and its source is disposed; there is then nothing left to cancel.</summary>
    private static void CancelDownload(CancellationTokenSource download)
    {
        try { download.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private static async Task<StartupOutcome> ReportFailureAsync(StartupViewModel viewModel, Exception exception)
    {
        Trace.TraceWarning($"Update failed: {exception}");
        viewModel.ShowFailure(exception is UpdateException ? exception.Message : $"Something went wrong while downloading: {exception.Message}");
        await viewModel.NextChoiceAsync();
        return StartupOutcome.LaunchApp;
    }

    private static IStartupScreen Open(Func<StartupViewModel, IStartupScreen> createScreen, StartupViewModel viewModel)
    {
        var screen = createScreen(viewModel);
        screen.Show();
        return screen;
    }
}
