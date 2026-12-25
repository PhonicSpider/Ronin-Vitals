using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

public partial class CheckItemViewModel : ObservableObject
{
    private readonly CheckDefinition _definition;

    public CheckItemViewModel(CheckDefinition definition)
    {
        _definition = definition;
    }

    public string Label => _definition.Label;
    public bool HasFix => _definition.FixLabel is not null;
    public string FixLabel => _definition.FixLabel ?? string.Empty;
    public bool ShowFixArea => HasFix && ShowResult && Status is CheckStatus.Warn or CheckStatus.Bad;

    /// <summary>Whether this entry actually changes something (ApplyFix set) vs. just shows
    /// static advice (FixInfoText only, e.g. a router setting Vitals can't touch). Drives the
    /// post-click button label - "Applied" is wrong/misleading for an entry that never applied
    /// anything.</summary>
    public bool IsRealFix => _definition.ApplyFix is not null;

    /// <summary>Whether pressing the fix brings up the administrator prompt.</summary>
    public bool FixNeedsAdmin => _definition.ApplyFix is { } fix && AdminFixes.Contains(fix.Method.Name);

    private static readonly HashSet<string> AdminFixes =
    [
        nameof(NetworkDiagnosticsService.RenewIpAsync), nameof(NetworkDiagnosticsService.FlushDnsAsync),
        nameof(WifiDiagnosticsService.DisableWirelessPowerSavingAsync), nameof(WebAccessDiagnosticsService.SyncClockAsync),
        nameof(SecurityScanService.UpdateDefenderDefinitionsAsync),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private CheckStatus _status = CheckStatus.Pending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private string _resultText = string.Empty;

    /// <summary>The row read as one phrase for screen readers.</summary>
    public string AccessibleName => CheckStatusNames.Describe(Status, Label, ResultText);

    /// <summary>A list item with no name of its own is announced as its class name, so the name comes from here.</summary>
    public override string ToString() => AccessibleName;

    [ObservableProperty] private bool _showResult;
    [ObservableProperty] private bool _fixApplied;
    [ObservableProperty] private bool _fixInProgress;
    [ObservableProperty] private string _fixMessage = string.Empty;

    /// <summary>The real command (or its closest PowerShell equivalent, for in-process .NET/WMI
    /// checks) and raw reading behind ResultText - only populated for checks that set them on
    /// their CheckResult, used by the Tech Mode console instead of repeating the friendly text a
    /// regular user already sees. Null for scripted checks and any real check that hasn't been
    /// given technical detail yet.</summary>
    public string? TechCommand { get; private set; }
    public string? TechDetail { get; private set; }

    /// <summary>The full lists the check found (open ports, scheduled tasks), kept for the HTML report; the on-screen result stays short.</summary>
    public IReadOnlyList<ReportTable> Tables { get; private set; } = [];

    /// <summary>This check as it should read in a report. Guidance is only offered when something needs attention.</summary>
    public ReportEntry ToReportEntry() =>
        new(Label, Status, ResultText, Status is CheckStatus.Warn or CheckStatus.Bad ? _definition.FixInfoText : null, TechCommand, TechDetail, Tables);

    public bool HasFixMessage => FixMessage.Length > 0;

    partial void OnStatusChanged(CheckStatus value) => OnPropertyChanged(nameof(ShowFixArea));
    partial void OnShowResultChanged(bool value) => OnPropertyChanged(nameof(ShowFixArea));
    partial void OnFixMessageChanged(string value) => OnPropertyChanged(nameof(HasFixMessage));

    public void Reset()
    {
        Status = CheckStatus.Pending;
        ResultText = string.Empty;
        ShowResult = false;
        FixApplied = false;
        FixMessage = string.Empty; // otherwise guidance opened on a previous run stays showing after "Run again"
        Tables = [];
    }

    /// <summary>
    /// Runs the check. The token lets the card call off a slow one (such as a system file scan) when the user leaves, and
    /// <paramref name="isStillWanted"/> keeps a result that arrives after the card was reset from overwriting the next run's row.
    /// </summary>
    public async Task CompleteAsync(CancellationToken cancellation = default, Func<bool>? isStillWanted = null)
    {
        if (_definition.RealCheck is not null)
        {
            var result = await RunGuardedAsync(_definition.RealCheck, cancellation);
            if (isStillWanted is not null && !isStillWanted()) return;

            Status = result.Status;
            ResultText = result.ResultText;
            TechCommand = result.TechCommand;
            TechDetail = result.TechDetail;
            Tables = result.Tables ?? [];
        }
        else
        {
            Status = _definition.ScriptedStatus;
            ResultText = _definition.ResultText;
            TechCommand = null;
            TechDetail = null;
            Tables = [];
        }
        ShowResult = true;
    }

    /// <summary>One check failing in an unexpected way must not stop the rest of the run, so it becomes a warning that says what went wrong.</summary>
    private static async Task<CheckResult> RunGuardedAsync(Func<CheckResult> check, CancellationToken cancellation)
    {
        try
        {
            var troubles = PowerShellTroubleNote.Begin();
            var result = await CheckCancellation.RunAsync(check, cancellation);
            return WithReason(result, troubles.FirstOrDefault());
        }
        catch (Exception exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Vitals couldn't finish this check. The rest of the checks carry on.",
                TechDetail: CheckText.DescribeException(exception));
        }
    }

    /// <summary>A check PowerShell kept from running says why. One that found a real problem anyway keeps it.</summary>
    private static CheckResult WithReason(CheckResult result, string? reason) => result.Status switch
    {
        _ when reason is null => result,
        CheckStatus.NotChecked => result with { ResultText = $"Not checked on this system. {reason}" },
        CheckStatus.Pass => result,
        _ => result with { ResultText = $"{result.ResultText} {reason}" },
    };

    /// <summary>Stays enabled while it works: a disabled button loses keyboard focus. The guard below stops a second press.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ApplyFix()
    {
        if (FixApplied || FixInProgress) return;

        if (_definition.ApplyFix is null)
        {
            FixApplied = true;
            FixMessage = _definition.FixInfoText ?? string.Empty;
            return;
        }

        FixInProgress = true;
        FixMessage = string.Empty;
        try
        {
            var outcome = await SafeFixService.ApplyAsync(
                _definition.FixLabel ?? _definition.Label,
                _definition.Tier,
                _definition.ApplyFix,
                _definition.UndoFix);

            FixApplied = outcome.Succeeded;
            FixMessage = outcome.Message;
        }
        finally
        {
            FixInProgress = false;
        }
    }
}
