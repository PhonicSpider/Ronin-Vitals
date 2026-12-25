using System.IO;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using RoninVitals.Modules;
using RoninVitals.Services;
using RoninVitals.Services.Admin;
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
        WatchForUnexpectedErrors();

        // A copy of a single-file app sent ahead to run setup and open whatever results. It shows no window of its own.
        if (FinishPlan.Parse(e.Args) is { } finish)
        {
            UpdateFinisher.Run(finish, new FinishMachine());
            Shutdown();
            return;
        }

        // A single-file copy started by itself to be the admin helper. It shows no window.
        if (e.Args is [ElevatedHelperStarter.HelperSwitch, .. var helperArguments])
        {
            Shutdown(RunAsHelper(helperArguments));
            return;
        }

        if (!PassesStartCheck(e.Args))
        {
            Shutdown();
            return;
        }

        if (StartedAgainAsAdministrator(e.Args))
        {
            Shutdown();
            return;
        }

        // Finds the PowerShell this PC can use while the window is still opening.
        _ = Task.Run(() => PowerShellHost.Current);
        ActionLogService.StartSaving(ActionLogStore.ForThisPc());

        ModuleHost.Load(ModuleHost.FoldersFor(AppUpdateService.InstalledRoot, AppContext.BaseDirectory));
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

    /// <summary>On its own thread, so the lock and sign-out notices arrive while this one waits.</summary>
    private static int RunAsHelper(string[] arguments)
    {
        var exitCode = 1;
        var helper = new Thread(() => exitCode = AdminHelperProgram.Run(arguments, Environment.ProcessPath));
        helper.Start();
        helper.Join();
        return exitCode;
    }

    /// <summary>For the "Start as administrator" setting. Declining the prompt, or any failure, carries on without the rights.</summary>
    private static bool StartedAgainAsAdministrator(string[] args)
    {
        if (ElevationService.IsElevated || !AppSettingsStore.ForThisPc().Load().StartAsAdministrator) return false;

        var problem = AdminStart.Relaunch(args);
        if (problem is not null && problem != AdminStart.Declined)
            MessageBox.Show($"Ronin Vitals couldn't start as administrator, so it started normally. {problem}", "Ronin Vitals", MessageBoxButton.OK, MessageBoxImage.Warning);
        return problem is null;
    }

    /// <summary>See <see cref="StartGuard"/>. False when this copy must not go on starting.</summary>
    private static bool PassesStartCheck(string[] args)
    {
        var folder = Path.GetDirectoryName(Environment.ProcessPath);
        if (folder is null || !StartGuard.IsFolderBuild(folder, ReleaseBuild.IsSingleFile)) return true;

        var launcher = Path.Combine(Path.GetDirectoryName(folder)!, AppLayout.LauncherName);
        var own = FileSignatures.Read(Environment.ProcessPath!);
        var trusted = File.Exists(launcher) && (!own.IsValid || PublisherRules.IsSamePublisher(own, FileSignatures.Read(launcher)));

        switch (StartGuard.Judge(isFolderBuild: true, trusted ? launcher : null, args, ProgramOfProcess))
        {
            case StartVerdict.Run:
                return true;
            case StartVerdict.StartThroughLauncher:
                new FinishMachine().Start(launcher, args);
                return false;
            default:
                MessageBox.Show("Ronin Vitals' own files are missing or have been changed, so it will not start. Install it again, or unzip a fresh copy.",
                    "Ronin Vitals", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
        }
    }

    private static string? ProgramOfProcess(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.MainModule?.FileName;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Shows what changed in this version the first time it runs, once the app is up so the window never delays starting. The update
    /// check usually has the notes already; otherwise they are fetched, unless the same switch that turns the update check off is set.
    /// Only the published app does this.
    /// </summary>
    private static async Task ShowWhatsNewIfNewAsync(string[] args, string? notesAlreadyFetched, Window owner)
    {
        if (!AppUpdateService.CanUpdateInPlace && AppUpdateService.InstalledRoot is null) return;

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
        var installedRoot = AppUpdateService.InstalledRoot;
        if (!AppUpdateService.CanUpdateInPlace && installedRoot is null) return launchApp;

        try
        {
            AppUpdateService.CleanUpPreviousVersion(Environment.ProcessPath!);
            if (AppUpdateRules.IsUpdateCheckDisabled(args, Environment.GetEnvironmentVariable(AppUpdateRules.SkipUpdateCheckVariable))) return launchApp;

            if (AppUpdateRules.PlatformFor(RuntimeInformation.ProcessArchitecture) is not { } platform) return launchApp;

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            // An installed copy updates with setup, in place. A single-file copy is also offered the move to an installed one.
            var target = installedRoot is null
                ? new SetupTarget(null, Portable: false, AddOnFolder: Path.GetDirectoryName(Environment.ProcessPath))
                : new SetupTarget(installedRoot, PortableCopy.DataFolder(installedRoot) is not null, AddOnFolder: null);
            var updater = new AppUpdateService(http, AppUpdateService.CurrentVersion, platform) { Setup = target };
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
