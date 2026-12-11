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
    /// <summary>Start-up skips the update check when run with this, for a quick start or when offline on purpose.</summary>

    /// <summary>A check that finishes within this time never shows the loading screen.</summary>
    private static readonly TimeSpan ShowLoadingScreenAfter = TimeSpan.FromMilliseconds(700);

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

        ModuleHost.Load(AppContext.BaseDirectory);
        MergeModuleResources();

        base.OnStartup(e);

        // The loading screen must be able to close without ending the app, so shutdown is explicit until the main window is up.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (await CheckForUpdateAsync(e.Args) == StartupOutcome.Restarting)
        {
            Shutdown();
            return;
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        mainWindow.Show();
    }

    /// <summary>Looks for a newer version before the main window opens. Whatever goes wrong, the app still starts.</summary>
    private static async Task<StartupOutcome> CheckForUpdateAsync(string[] args)
    {
        if (!AppUpdateService.CanUpdateInPlace) return StartupOutcome.LaunchApp;

        try
        {
            AppUpdateService.CleanUpPreviousVersion(Environment.ProcessPath!);
            if (AppUpdateRules.IsUpdateCheckDisabled(args, Environment.GetEnvironmentVariable(AppUpdateRules.SkipUpdateCheckVariable))) return StartupOutcome.LaunchApp;

            if (AppUpdateRules.PlatformFor(RuntimeInformation.ProcessArchitecture) is not { } platform) return StartupOutcome.LaunchApp;

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var updater = new AppUpdateService(http, AppUpdateService.CurrentVersion, platform);
            return await new StartupUpdateFlow(updater, viewModel => new StartupWindow(viewModel), ShowLoadingScreenAfter).RunAsync();
        }
        catch (Exception exception)
        {
            Trace.TraceWarning($"The update check was skipped: {exception.Message}");
            return StartupOutcome.LaunchApp;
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
