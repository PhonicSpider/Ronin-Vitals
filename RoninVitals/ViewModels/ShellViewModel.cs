using System.Collections.ObjectModel;
using System.Windows;
using System.IO;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Models;
using RoninVitals.Modules;
using RoninVitals.Services;
using RoninVitals.Views;
using RoninVitals.Services.Admin;

namespace RoninVitals.ViewModels;

public partial class ShellViewModel : ObservableObject
{
    private readonly DispatcherTimer _vitalsTimer;
    private readonly DispatcherTimer _uptimeTimer;
    private readonly List<VitalMetricViewModel> _allVitals;
    private readonly SystemMetricsService _metrics = new();
    private readonly GpuLoadSampler _gpu = new();
    private readonly IReadOnlyList<ModuleCard> _moduleCards;

    public ShellViewModel(IReadOnlyList<IFeatureModule>? discovered = null)
    {
        // Entries from earlier sessions start tucked away behind a Show bar; a new entry brings the log up,
        // and it stays up (even past the undo window) until the person hides it.
        LogEntries = ActionLogService.Entries;
        HasLogEntries = LogEntries.Count > 0;
        IsLogHidden = HasLogEntries;
        LogEntries.CollectionChanged += (_, change) =>
        {
            HasLogEntries = LogEntries.Count > 0;
            if (change.Action == NotifyCollectionChangedAction.Add) IsLogHidden = false; // new news brings the panel back
        };

        var network = new VitalMetricViewModel("Network", "Vitals.Blue.Brush", _metrics.SampleNetwork);
        var cpu = new VitalMetricViewModel("CPU", "Vitals.Teal.Brush", _metrics.SampleCpu);
        var ram = new VitalMetricViewModel("RAM", "Vitals.Yellow.Brush", _metrics.SampleRam);

        var gpu = new VitalMetricViewModel("GPU", "Vitals.Green.Brush", _gpu.Sample);

        var driveNames = _metrics.GetFixedDriveNames();
        if (driveNames.Count == 0) driveNames = new List<string> { "C:" };
        var drives = driveNames
            .Select(name => new VitalMetricViewModel($"Disk {name}", "Vitals.Purple.Brush", () => _metrics.SampleDrive(name)))
            .ToList();

        DriveVitals = drives;
        HasMultipleDrives = drives.Count > 1;

        PrimaryVitals = HasMultipleDrives
            ? new List<VitalMetricViewModel> { network, cpu, ram, gpu }
            : new List<VitalMetricViewModel> { network, cpu, ram, gpu, drives[0] };

        _allVitals = new List<VitalMetricViewModel> { network, cpu, ram, gpu };
        _allVitals.AddRange(drives);

        _vitalsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        UptimeText = _metrics.SampleUptimeText();
        _vitalsTimer.Tick += (_, _) =>
        {
            foreach (var vital in _allVitals) vital.Sample();
            IsAdminOn = AdminAccess.Session.IsOn;
        };
        _vitalsTimer.Start();

        // Its own faster timer: the clock shows seconds, and sampling it on the 700 ms vitals timer
        // would repeat one second and skip the next. 250 ms keeps it ticking evenly, and reading the
        // tick counter is effectively free.
        _uptimeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _uptimeTimer.Tick += (_, _) => UptimeText = _metrics.SampleUptimeText();
        _uptimeTimer.Start();

        _moduleCards = InitializeModules(discovered ?? ModuleHost.Discovered);
        CurrentView = CreateHome();
    }

    /// <summary>Network/CPU/RAM/GPU, plus the single drive inline when there's only one.</summary>
    public IReadOnlyList<VitalMetricViewModel> PrimaryVitals { get; }

    /// <summary>Every detected fixed drive. Only rendered as its own row when there's more than one.</summary>
    public IReadOnlyList<VitalMetricViewModel> DriveVitals { get; }

    public bool HasMultipleDrives { get; }

    public ObservableCollection<ActionLogEntry> LogEntries { get; }

    [ObservableProperty] private object _currentView;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLogVisible))]
    [NotifyPropertyChangedFor(nameof(IsLogShowBarVisible))]
    private bool _hasLogEntries;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLogVisible))]
    [NotifyPropertyChangedFor(nameof(IsLogShowBarVisible))]
    private bool _isLogHidden;

    /// <summary>The action log shows once something is logged, until the person hides it. Hiding keeps the entries and their undo.</summary>
    public bool IsLogVisible => HasLogEntries && !IsLogHidden;

    /// <summary>A slim bar to bring the log back when there are entries but the log is tucked away.</summary>
    public bool IsLogShowBarVisible => HasLogEntries && IsLogHidden;

    [RelayCommand]
    private void HideLog() => IsLogHidden = true;

    [RelayCommand]
    private void ShowLog() => IsLogHidden = false;

    /// <summary>The report window drawn over the whole app while a report is being looked at; null when none is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReportClosed))]
    private ReportPreviewViewModel? _reportPreview;

    /// <summary>Lets the screen behind the report window be switched off while the report is open.</summary>
    public bool IsReportClosed => ReportPreview is null;

    /// <summary>System uptime as "Days:Hours:Minutes:Seconds", shown as floating text in the top bar (not
    /// a vitals tile - it has no gauge). Refreshed by its own timer so the seconds tick evenly.</summary>
    [ObservableProperty] private string _uptimeText = string.Empty;

    /// <summary>True while the elevated helper is running, which only happens when the app itself is not elevated.</summary>
    [ObservableProperty] private bool _isAdminOn;

    /// <summary>Off the window's thread: it waits for a running job to finish.</summary>
    [RelayCommand]
    private Task TurnAdminOff() => Task.Run(AdminAccess.Session.TurnOff);

    [RelayCommand]
    private async Task UndoEntry(ActionLogEntry entry) => await entry.UndoAsync();

    /// <summary>Asks the current screen whether the window may close.</summary>
    public Task<bool> CanCloseAsync() => LeaveGuard.CanLeaveAsync(CurrentView);

    private async void NavigateHome()
    {
        if (!await LeaveGuard.CanLeaveAsync(CurrentView)) return;
        CurrentView = CreateHome();
    }

    private HomeViewModel CreateHome() => new(NavigateToSection, NavigateToDrivers, _moduleCards, OpenModuleCard, NavigateToDebloat, RestorePointService.DescribeRecentPointAsync, NavigateToAnalyzer,
        ModuleHost.Problems, NavigateToSettings, ShowDocuments, ShowWidget);

    private async void NavigateToSettings()
    {
        if (!await LeaveGuard.CanLeaveAsync(CurrentView)) return;
        if (!await MayOpenSettingsAsync()) return;
        CurrentView = new SettingsViewModel(NavigateHome, AppUpdateService.InstalledRoot is { } root ? () => CheckFiles(root) : null,
            AppSettingsStore.ForThisPc(), AdminStart.OpenPowerShell);
    }

    private WidgetWindow? _widgetWindow;

    /// <summary>Swaps the full window for the small one, and gives up any administrator rights the helper holds.</summary>
    private void ShowWidget()
    {
        if (_widgetWindow is not null || Application.Current.MainWindow is not { } main) return;

        try
        {
            var viewModel = WidgetViewModel.ForThisPc(() => _widgetWindow?.Close(), () =>
            {
                _closingFromWidget = true;
                _widgetWindow?.Close();
            }, ElevationService.IsElevated);
            _widgetWindow = new WidgetWindow(viewModel, WidgetPositionStore.ForThisPc());
            _widgetWindow.Closed += (_, _) => LeaveWidget(main);
            _widgetWindow.Show();
        }
        catch (Exception exception)
        {
            _widgetWindow = null;
            MessageBox.Show($"Widget mode couldn't open: {exception.Message}", "Ronin Vitals", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _vitalsTimer.Stop();
        _uptimeTimer.Stop();
        _documentsWindow?.Close();
        main.Hide();
        _ = TurnAdminOff();
        IsAdminOn = false;
    }

    private bool _closingFromWidget;

    private void LeaveWidget(Window main)
    {
        _widgetWindow = null;
        _vitalsTimer.Start();
        _uptimeTimer.Start();
        main.Show();
        if (_closingFromWidget) main.Close(); // through the usual close, so a running change is still asked about
        else main.Activate();
        _closingFromWidget = false;
    }

    /// <summary>Settings is for administrators: the prompt comes up unless the rights are already held.</summary>
    private static async Task<bool> MayOpenSettingsAsync()
    {
        if (ElevationService.IsElevated || AdminAccess.Session.IsOn) return true;

        var reply = await Task.Run(() => AdminAccess.Session.Run(AdminJobs.Confirm));
        if (reply.ExitCode == 0) return true;

        // A declined prompt was the person's choice, so it needs no message.
        if (reply.Error != AdminReply.Declined)
            MessageBox.Show($"Settings couldn't be opened: {reply.Error}", "Ronin Vitals", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private DocumentsWindow? _documentsWindow;

    /// <summary>A window of its own, so a page can stay open beside what it explains. A second press brings it forward.</summary>
    private void ShowDocuments()
    {
        if (_documentsWindow is null)
        {
            _documentsWindow = new DocumentsWindow { Owner = Application.Current.MainWindow };
            _documentsWindow.Closed += (_, _) => _documentsWindow = null;
            _documentsWindow.Show();
        }

        _documentsWindow.Activate();
    }

    /// <summary>Closes and reopens through the launcher, which checks every file and offers to repair what is wrong.</summary>
    private static void CheckFiles(string installedRoot)
    {
        try
        {
            new FinishMachine().Start(Path.Combine(installedRoot, AppLayout.LauncherName), "--check-files");
            Application.Current.Shutdown();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show($"The file check couldn't be started: {exception.Message}", "Ronin Vitals", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Initializes the discovered modules and gathers their cards in module order. Modules that fail are skipped.</summary>
    private IReadOnlyList<ModuleCard> InitializeModules(IReadOnlyList<IFeatureModule> discovered)
    {
        if (discovered.Count == 0) return [];

        var context = new ModuleContext { NavigateHome = NavigateHome };
        var result = ModuleLoader.Initialize(discovered, context);
        foreach (var problem in result.Problems)
        {
            Trace.TraceWarning(problem);
        }

        var collected = ModuleLoader.CollectCards(result.Modules);
        foreach (var problem in collected.Problems)
        {
            Trace.TraceWarning(problem);
        }
        return collected.Cards;
    }

    private async void OpenModuleCard(ModuleCard card)
    {
        if (!await LeaveGuard.CanLeaveAsync(CurrentView)) return;

        var screen = card.TryCreateScreen();
        if (screen is null)
        {
            Trace.TraceWarning($"The screen for the card \"{card.Title}\" could not be opened, so the current screen was kept.");
            return;
        }
        CurrentView = screen;
    }

    private async void NavigateToSection(SectionKey key)
    {
        if (!await LeaveGuard.CanLeaveAsync(CurrentView)) return;
        CurrentView = new SymptomsViewModel(key, NavigateHome, ShowReport);
    }

    private void ShowReport(ReportPreviewViewModel preview)
    {
        preview.CloseRequested += (_, _) => ReportPreview = null;
        ReportPreview = preview;
    }

    private async void NavigateToDebloat()
    {
        if (!await LeaveGuard.CanLeaveAsync(CurrentView)) return;
        var debloatViewModel = new DebloatViewModel(NavigateHome);
        CurrentView = debloatViewModel;
        await debloatViewModel.LoadAsync();
    }

    private async void NavigateToAnalyzer()
    {
        if (!await LeaveGuard.CanLeaveAsync(CurrentView)) return;
        CurrentView = new AnalyzerViewModel(NavigateHome);
    }

    private async void NavigateToDrivers()
    {
        if (!await LeaveGuard.CanLeaveAsync(CurrentView)) return;
        var driversViewModel = new DriversViewModel(NavigateHome);
        CurrentView = driversViewModel;
        await driversViewModel.StartScanAsync();
    }
}
