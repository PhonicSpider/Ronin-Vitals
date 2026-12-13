using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using RoninVitals.Modules;
using RoninVitals.Services;
using RoninVitals.ViewModels;
using RoninVitals.Views;

namespace RoninVitals;

public partial class App : Application
{
    /// <summary>A check that finishes within this time never shows the loading screen.</summary>
    private static readonly TimeSpan ShowLoadingScreenAfter = TimeSpan.FromMilliseconds(700);

    private static int _isReportingCrash;

    protected override async void OnStartup(StartupEventArgs e)
    {
        // Elevated helper mode: relaunched by ElevatedHelperLauncher to do one admin-only job. Exits without showing a window.
        if (e.Args.Length >= 2 && e.Args[0] == RestorePointService.ElevatedArg)
        {
            Environment.Exit(RestorePointService.RunElevatedCreateRestorePoint(e.Args[1]));
            return;
        }

        if (e.Args.Length >= 2 && e.Args[0] == DriveFragmentationService.ElevatedArg)
        {
            Environment.Exit(DriveFragmentationService.RunElevatedAnalyze(e.Args[1]));
            return;
        }

        // After the helper modes above: a hidden helper must never sit waiting behind a message box.
        WatchForUnexpectedErrors();

        ActionLogService.StartSaving(ActionLogStore.ForThisPc());

        ModuleHost.Load(AppContext.BaseDirectory);
        MergeModuleResources();

        base.OnStartup(e);

        // The loading screen must be able to close without ending the app, so shutdown is explicit until the main window is up.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var updateCheck = await CheckForUpdateAsync(e.Args);
        if (updateCheck.Outcome == StartupOutcome.Restarting)
        {
            Shutdown();
            return;
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        mainWindow.Show();

        await ShowWhatsNewIfNewAsync(e.Args, updateCheck.RunningVersionNotes, mainWindow);
    }

    /// <summary>
    /// Shows what changed in this version the first time it runs, once the app is up so the window never delays starting. The update
    /// check usually has the notes already; otherwise they are fetched, unless the same switch that turns the update check off is set.
    /// Only the published app does this.
    /// </summary>
    private static async Task ShowWhatsNewIfNewAsync(string[] args, string? notesAlreadyFetched, Window owner)
    {
        if (!AppUpdateService.CanUpdateInPlace) return;

        try
        {
            var mayUseNetwork = !AppUpdateRules.IsUpdateCheckDisabled(args, Environment.GetEnvironmentVariable(AppUpdateRules.SkipUpdateCheckVariable));
            using var http = new HttpClient();
            var updater = new AppUpdateService(http, AppUpdateService.CurrentVersion, AppUpdateRules.PlatformFor(RuntimeInformation.ProcessArchitecture) ?? string.Empty);
            var flow = new WhatsNewFlow(WhatsNewStore.ForThisPc(), updater.FetchReleaseNotesAsync);

            if (await flow.PrepareAsync(AppUpdateService.CurrentVersion, notesAlreadyFetched, mayUseNetwork, CancellationToken.None) is { } content)
                new WhatsNewWindow(content) { Owner = owner }.ShowDialog();
        }
        catch (Exception exception)
        {
            Trace.TraceWarning($"The what's new screen was skipped: {exception.Message}");
        }
    }

    /// <summary>
    /// Saves a report, and tells the person, when something unexpected stops the app. Otherwise an elevated app that fails halfway
    /// through a change would vanish without a word.
    /// </summary>
    private void WatchForUnexpectedErrors()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            ReportAndClose(args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception) ReportAndClose(exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            // The app keeps running after this, so it is noted but not reported as a crash.
            Trace.TraceWarning($"A background task failed and nobody was waiting for it: {args.Exception.Message}");
            args.SetObserved();
        };
    }

    private void ReportAndClose(Exception exception)
    {
        // Another failure may happen while the message is showing (it keeps the window's messages going); only the first is reported.
        if (Interlocked.Exchange(ref _isReportingCrash, 1) == 1) return;

        var reportPath = SaveCrashReport(exception);
        MessageBox.Show(
            CrashReportRules.UserMessage(reportPath ?? "(the report couldn't be saved)"),
            "Ronin Vitals",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        Environment.Exit(1);
    }

    private static string? SaveCrashReport(Exception exception) =>
        CrashLog.Write(exception, AppUpdateService.CurrentVersion, RuntimeInformation.OSDescription, RuntimeInformation.ProcessArchitecture.ToString());

    /// <summary>What the start-up update check ended with, and the running version's release notes if it received them.</summary>
    private sealed record UpdateCheckOutcome(StartupOutcome Outcome, string? RunningVersionNotes = null);

    /// <summary>Looks for a newer version before the main window opens. Whatever goes wrong, the app still starts.</summary>
    private static async Task<UpdateCheckOutcome> CheckForUpdateAsync(string[] args)
    {
        var launchApp = new UpdateCheckOutcome(StartupOutcome.LaunchApp);
        if (!AppUpdateService.CanUpdateInPlace) return launchApp;

        try
        {
            AppUpdateService.CleanUpPreviousVersion(Environment.ProcessPath!);
            if (AppUpdateRules.IsUpdateCheckDisabled(args, Environment.GetEnvironmentVariable(AppUpdateRules.SkipUpdateCheckVariable))) return launchApp;

            if (AppUpdateRules.PlatformFor(RuntimeInformation.ProcessArchitecture) is not { } platform) return launchApp;

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var updater = new AppUpdateService(http, AppUpdateService.CurrentVersion, platform);
            var flow = new StartupUpdateFlow(updater, viewModel => new StartupWindow(viewModel), ShowLoadingScreenAfter);
            var outcome = await flow.RunAsync();
            return new UpdateCheckOutcome(outcome, flow.RunningVersionNotes);
        }
        catch (Exception exception)
        {
            Trace.TraceWarning($"The update check was skipped: {exception.Message}");
            return launchApp;
        }
    }

    /// <summary>Adds each module's styles and templates to the application. A bad dictionary is skipped, never fatal.</summary>
    private void MergeModuleResources()
    {
        foreach (var module in ModuleHost.Discovered)
        {
            try
            {
                if (module.Resources is { } resources)
                {
                    Resources.MergedDictionaries.Add(resources);
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"An optional module's resources could not be added, so they were skipped: {ex.Message}");
            }
        }
    }
}
