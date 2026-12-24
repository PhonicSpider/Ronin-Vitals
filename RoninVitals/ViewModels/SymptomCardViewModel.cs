using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Models;
using RoninVitals.Services;
using RoninVitals.Services.Admin;

namespace RoninVitals.ViewModels;

public partial class SymptomCardViewModel : ObservableObject
{
    private readonly Symptom _symptom;
    private readonly Action<SymptomCardViewModel> _requestExpand;
    private readonly Action _requestCollapse;
    private readonly Action<ReportPreviewViewModel>? _showReport;

    public SymptomCardViewModel(Symptom symptom, Action<SymptomCardViewModel> requestExpand, Action requestCollapse, Action<ReportPreviewViewModel>? showReport = null)
    {
        _symptom = symptom;
        _requestExpand = requestExpand;
        _requestCollapse = requestCollapse;
        _showReport = showReport;
        Checks = new ObservableCollection<CheckItemViewModel>(
            symptom.Checks.Select(check => new CheckItemViewModel(check)));
    }

    public string Id => _symptom.Id;
    public string Title => _symptom.Title;
    public string Subtitle => _symptom.Subtitle;
    public bool IsCatchAll => _symptom.IsCatchAll;
    public int CheckCount => _symptom.Checks.Count;

    /// <summary>A list item with no name of its own is announced as its class name, so the name comes from here.</summary>
    public override string ToString() => Title;

    public ObservableCollection<CheckItemViewModel> Checks { get; }

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isSiblingCollapsed;
    [ObservableProperty] private bool _isGatheringInfo;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _hasRunOnce;
    [ObservableProperty] private bool _showSummary;
    [ObservableProperty] private bool _summaryHasIssues;
    [ObservableProperty] private string _summaryText = string.Empty;

    /// <summary>Only non-null once a diagnostic run has started with Tech Mode on - see
    /// RunDiagnosticAsync. Not recreated on every run; the same console (and its underlying
    /// shell process, once the technician has used it) persists across "Run again" within one
    /// card expansion, only torn down when the card collapses (SymptomsViewModel.CollapseExpanded).</summary>
    public TechConsoleViewModel? Console { get; private set; }

    [ObservableProperty] private bool _isTechConsoleVisible;

    /// <summary>How long after a diagnostic run starts before the Tech Mode console zooms in.</summary>
    public static TimeSpan TechConsoleRevealDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Set by the "Checking Your Vitals..." pre-flight step (see GatherInformationAsync)
    /// - re-verified drive/partition data for this machine, for future checks to draw on.</summary>
    public IReadOnlyList<DriveInventoryEntry> DriveInventory { get; private set; } = Array.Empty<DriveInventoryEntry>();

    /// <summary>
    /// Whether a card's report opens by itself when its checks finish. A settable static so a future setting, and the tests,
    /// can turn it off; the "Show report" button still works either way.
    /// </summary>
    public static bool ShowReportAutomatically { get; set; } = true;

    /// <summary>Counts how many times the card has been reset, so a run the user backed out of can tell it is no longer wanted.</summary>
    private int _runGeneration;

    /// <summary>Called off when the card is reset, which stops a scan still running for a run nobody is watching.</summary>
    private CancellationTokenSource _runCancellation = new();

    public string RunButtonLabel => IsRunning ? "Checking…" : HasRunOnce ? "Run again" : "Run diagnostic";

    [ObservableProperty] private bool _isCreatingReport;

    /// <summary>The "View report" button shows once a run has finished, on cards that offer a report.</summary>
    public bool ShowReportButton => _symptom.ReportTitle is not null && HasRunOnce && !IsRunning;
    public string ReportButtonLabel => IsCreatingReport ? "Preparing report…" : "Show report";

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(RunButtonLabel));
        OnPropertyChanged(nameof(ShowReportButton));
    }

    partial void OnHasRunOnceChanged(bool value)
    {
        OnPropertyChanged(nameof(RunButtonLabel));
        OnPropertyChanged(nameof(ShowReportButton));
    }

    partial void OnIsCreatingReportChanged(bool value) => OnPropertyChanged(nameof(ReportButtonLabel));

    [RelayCommand]
    private void Expand()
    {
        if (IsExpanded) return;
        _requestExpand(this);
    }

    [RelayCommand]
    private void Collapse() => _requestCollapse();

    public void ResetRun()
    {
        _runGeneration++;
        _runCancellation.Cancel();
        _runCancellation = new CancellationTokenSource();
        IsRunning = false;
        HasRunOnce = false;
        ShowSummary = false;
        IsTechConsoleVisible = false;
        Console?.Clear();
        foreach (var check in Checks) check.Reset();
    }

    /// <summary>Tears down the console's shell process (if the technician ever used one) - called
    /// from SymptomsViewModel.CollapseExpanded so a PowerShell process doesn't keep running for
    /// every card the user has ever expanded in a session.</summary>
    public void DisposeConsole()
    {
        Console?.Dispose();
        Console = null;
    }

    /// <summary>
    /// Real background work for the "Checking Your Vitals..." pre-flight step shown once per card expand. The checklist is
    /// revealed as soon as the work is done. The caller (SymptomsViewModel.ExpandCard) sets IsGatheringInfo=true before
    /// flipping IsExpanded, so the initial expand animation measures the small loading view instead of the full checklist.
    /// </summary>
    public async Task GatherInformationAsync()
    {
        try
        {
            DriveInventory = await EnvironmentInfoService.GatherDriveInventoryAsync();
        }
        finally
        {
            IsGatheringInfo = false;
        }
    }

    /// <summary>Stays enabled while it runs: a disabled button loses keyboard focus, which sends keyboard and screen reader users back to the top. The guard below stops a second run.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RunDiagnosticAsync()
    {
        if (IsRunning) return;
        IsRunning = true;
        ShowSummary = false;
        using var oneAdminRequest = AdminAccess.Session.OneRequest();
        foreach (var check in Checks) check.Reset();

        if (TechModeService.Instance.IsEnabled)
        {
            Console ??= new TechConsoleViewModel();
            OnPropertyChanged(nameof(Console));
            Console.Clear();
            _ = RevealTechConsoleAsync(_runGeneration);
        }

        var generation = _runGeneration;
        var cancellation = _runCancellation.Token;
        var issues = 0;
        var notChecked = 0;
        foreach (var check in Checks)
        {
            check.Status = CheckStatus.Running;
            await check.CompleteAsync(cancellation, () => generation == _runGeneration);
            if (generation != _runGeneration) return; // the user left the card; the reset already cleared everything and a newer run may own this row
            if (check.Status is CheckStatus.Warn or CheckStatus.Bad) issues++;
            else if (check.Status == CheckStatus.NotChecked) notChecked++;
            Console?.AppendSystemLine(check.TechCommand ?? check.Label, check.TechDetail ?? check.ResultText);
        }

        HasRunOnce = true;
        IsRunning = false;
        var summary = ReportSummaryRules.CardVerdict(issues, notChecked);
        SummaryHasIssues = summary.HasIssues;
        SummaryText = summary.Text;
        ShowSummary = true;

        if (ShowReportAutomatically && ShowReportButton) await ViewReportAsync();
    }

    /// <summary>Shows the results of the run just finished as a report in the app. Nothing is saved until the user asks, and nothing on the PC is changed.</summary>
    [RelayCommand]
    private async Task ViewReportAsync()
    {
        if (_symptom.ReportTitle is not { } reportTitle || IsCreatingReport) return;

        IsCreatingReport = true;
        var entries = Checks.Select(check => check.ToReportEntry()).ToList();
        try
        {
            var createdAt = DateTimeOffset.Now;
            var html = await Task.Run(() => ReportService.BuildHtml(reportTitle, Title, entries, createdAt));
            _showReport?.Invoke(new ReportPreviewViewModel(reportTitle, html, createdAt));
        }
        finally
        {
            IsCreatingReport = false;
        }
    }

    /// <summary>Fire-and-forget from RunDiagnosticAsync - deliberately not awaited inline, so the
    /// checklist's own pacing/completion is never blocked by this purely cosmetic delay.</summary>
    private async Task RevealTechConsoleAsync(int generation)
    {
        await Task.Delay(TechConsoleRevealDelay);
        if (generation == _runGeneration) IsTechConsoleVisible = true; // not if the card was reset in the meantime
    }
}
