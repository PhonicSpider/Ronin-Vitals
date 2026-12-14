using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Models;
using RoninVitals.Modules;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

public sealed record DebloatGroupViewModel(string Title, IReadOnlyList<DebloatRowViewModel> Rows)
{
    /// <summary>A list item with no name of its own is announced as its class name, so the name comes from here.</summary>
    public override string ToString() => Title;
}

/// <summary>
/// The debloat screen: check where every item stands, let the person tick what they want gone, show it back
/// to them, then make the changes behind one restore point.
/// </summary>
public sealed partial class DebloatViewModel : ObservableObject, ICanLeave
{
    private const string SystemProtectionTool = "SystemPropertiesProtection.exe";

    private readonly Action _navigateHome;
    private readonly DebloatService _service;
    private readonly Func<string, Task<RestorePointResult>> _createRestorePoint;
    private readonly Action<ActionLogEntry> _record;
    private readonly Action<string> _open;
    private readonly Func<Task<string?>> _describeRecentRestorePoint;

    public DebloatViewModel(Action navigateHome)
        : this(navigateHome, new DebloatService(new WindowsDebloatMachine()), DebloatCatalog.Items,
            RestorePointService.CreateRestorePointAsync, ActionLogService.Record, Open, RestorePointService.DescribeRecentPointAsync)
    {
    }

    internal DebloatViewModel(
        Action navigateHome,
        DebloatService service,
        IReadOnlyList<DebloatItem> items,
        Func<string, Task<RestorePointResult>> createRestorePoint,
        Action<ActionLogEntry> record,
        Action<string> open,
        Func<Task<string?>>? describeRecentRestorePoint = null)
    {
        _navigateHome = navigateHome;
        _service = service;
        _createRestorePoint = createRestorePoint;
        _record = record;
        _open = open;
        _describeRecentRestorePoint = describeRecentRestorePoint ?? (() => Task.FromResult<string?>(null));

        Rows = items.Select(item => new DebloatRowViewModel(item)).ToList();
        foreach (var row in Rows) row.PropertyChanged += OnRowChanged;

        Groups = Rows.GroupBy(row => row.Item.Group)
            .OrderBy(group => group.Key)
            .Select(group => new DebloatGroupViewModel(TitleOf(group.Key), group.ToList()))
            .ToList();
    }

    public IReadOnlyList<DebloatRowViewModel> Rows { get; }
    public IReadOnlyList<DebloatGroupViewModel> Groups { get; }

    [ObservableProperty] private bool _isReviewing;
    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private string? _resultMessage;
    [ObservableProperty] private bool _needsSystemRestore;
    [ObservableProperty] private string? _accountWarning;
    [ObservableProperty] private string? _earlierRestorePointNotice;
    [ObservableProperty] private IReadOnlyList<DebloatRowViewModel> _reviewRows = [];

    public bool HasEarlierRestorePointNotice => EarlierRestorePointNotice is not null;

    partial void OnEarlierRestorePointNoticeChanged(string? value) => OnPropertyChanged(nameof(HasEarlierRestorePointNotice));

    public int SelectedCount => Rows.Count(row => row.IsSelected);
    public bool CanReview => SelectedCount > 0 && !IsWorking;
    public string SelectionText => SelectedCount == 0 ? "Nothing ticked" : $"{SelectedCount} ticked";
    public string ReviewButtonText => SelectedCount switch
    {
        0 => "Review changes",
        1 => "Review 1 change",
        _ => $"Review {SelectedCount} changes",
    };

    partial void OnIsWorkingChanged(bool value) => OnSelectionChanged();

    /// <summary>Leaving or closing is held while changes are running, so none is cut off half way.</summary>
    public Task<bool> CanLeaveAsync() => Task.FromResult(!IsWorking);

    /// <summary>Settings are quick to read, so they fill in first; the one slow question about apps follows.</summary>
    public async Task LoadAsync()
    {
        var otherUser = await Task.Run(() => _service.OtherSignedInUser);
        if (otherUser is not null)
        {
            AccountWarning = $"{otherUser} is signed in, but Ronin Vitals couldn't find their profile. " +
                "Apps and personal settings are locked, because changes could land on the wrong account.";
            foreach (var row in Rows.Where(row => row.Item.IsPerUser)) row.Lock();
        }

        await CheckAsync(Rows.Where(row => !row.Item.IsApp).ToList());
        await CheckAsync(Rows.Where(row => row.Item.IsApp).ToList());
    }

    [RelayCommand]
    private void Back() => _navigateHome();

    [RelayCommand]
    private async Task ReviewAsync()
    {
        if (!CanReview) return;

        ResultMessage = null;
        NeedsSystemRestore = false;
        EarlierRestorePointNotice = null;
        ReviewRows = Rows.Where(row => row.IsSelected).ToList();
        IsReviewing = true;

        // Approving waits for this, so the person always sees the note before they confirm.
        IsLoadingNotice = true;
        try
        {
            EarlierRestorePointNotice = await _describeRecentRestorePoint();
        }
        finally
        {
            IsLoadingNotice = false;
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _isLoadingNotice;

    private bool CanApply => !IsLoadingNotice;

    [RelayCommand]
    private void CancelReview() => IsReviewing = false;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var chosen = Rows.Where(row => row.IsSelected).ToList();
        if (IsWorking || chosen.Count == 0) return;

        // Whoever is signed in may have changed since the screen loaded; per-user changes would land on the wrong account.
        if (await Task.Run(() => _service.OtherSignedInUser) is not null)
        {
            chosen = chosen.Where(row => !row.Item.IsPerUser).ToList();
            if (chosen.Count == 0)
            {
                IsReviewing = false;
                ResultMessage = "Nothing was changed. Your choices are personal settings, and Vitals couldn't find the signed-in person's profile to change them.";
                return;
            }
        }

        IsWorking = true;
        IsReviewing = false;
        ResultMessage = null;
        NeedsSystemRestore = false;
        try
        {
            // Things may have changed since the screen loaded; checking again drops anything already done.
            ProgressText = "Checking your choices…";
            await CheckAsync(chosen);
            var pending = chosen.Where(row => row.IsSelected).ToList();
            var alreadyDone = chosen.Count(row => row.State == DebloatState.Done);

            if (pending.Count == 0)
            {
                ResultMessage = alreadyDone > 0
                    ? "Nothing to do. Your choices were already done."
                    : "Nothing was changed, because your choices couldn't be checked.";
                return;
            }

            ProgressText = "Making a restore point, then your changes. This can take a few minutes…";
            var batch = await SafeFixService.ApplyBatchAsync("Ronin Vitals debloat",
                pending.Select(CreateChangeStep).ToList(), _createRestorePoint, _record);

            if (!batch.CheckpointCreated)
            {
                NeedsSystemRestore = true;
                ResultMessage = $"Nothing was changed, because a safety checkpoint couldn't be made first. {batch.CheckpointMessage}";
                return;
            }

            ProgressText = "Checking the results…";
            await CheckAsync(pending);
            ResultMessage = Summarise(batch.Steps, alreadyDone);
        }
        finally
        {
            IsWorking = false;
        }
    }

    /// <summary>Putting a Windows default back is harmless on its own, so it needs no restore point.</summary>
    [RelayCommand]
    private async Task TurnBackOnAsync(DebloatRowViewModel row)
    {
        if (IsWorking || !row.CanTurnBackOn) return;

        IsWorking = true;
        ProgressText = $"Turning {row.Item.Name} back on…";
        try
        {
            var step = CreateStep(row, $"Turned back on: {row.Item.Name}", _service.CreateRestore(row.Item));
            var outcome = await SafeFixService.RunStepAsync(step, _record);
            await CheckAsync([row]);
            // The line itself shows the new state, so only a failure needs a message.
            if (!outcome.Succeeded) ResultMessage = outcome.Message;
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private void Reinstall(DebloatRowViewModel row) =>
        _open($"ms-windows-store://search/?query={Uri.EscapeDataString(row.Item.StoreSearchTerm ?? row.Item.Name)}");

    [RelayCommand]
    private void OpenSystemProtection() => _open(SystemProtectionTool);

    private async Task CheckAsync(IReadOnlyList<DebloatRowViewModel> rows)
    {
        if (rows.Count == 0) return;

        var checks = await Task.Run(() =>
        {
            var installedApps = rows.Any(row => row.Item.IsApp) ? _service.GetInstalledApps() : null;
            return rows.Select(row => (State: _service.ReadState(row.Item, installedApps),
                CanTurnBackOn: _service.CanTurnBackOn(row.Item))).ToList();
        });

        foreach (var (row, check) in rows.Zip(checks))
            row.Show(check.State, check.CanTurnBackOn);
    }

    private FixStep CreateChangeStep(DebloatRowViewModel row)
    {
        var description = row.Item.IsApp ? $"Removed {row.Item.Name}" : $"Switched off {row.Item.Name}";
        return CreateStep(row, description, _service.CreateChange(row.Item));
    }

    private FixStep CreateStep(DebloatRowViewModel row, string description, DebloatChange change) =>
        new(description, change.Apply)
        {
            // Undo is pressed in the action log, so it also has to bring this screen's line up to date.
            Undo = change.Undo is null ? null : async () =>
            {
                var undone = await change.Undo();
                await CheckAsync([row]);
                return undone;
            },
            ExtraNote = row.Item.IsApp ? "To get it back, use Get from Store on the Debloat screen." : null,
        };

    private static string Summarise(IReadOnlyList<FixOutcome> outcomes, int alreadyDone)
    {
        var made = outcomes.Count(outcome => outcome.Succeeded);
        List<string> sentences = [made == 1 ? "1 change made." : $"{made} changes made."];

        if (alreadyDone > 0)
            sentences.Add(alreadyDone == 1 ? "1 was already done, so it was skipped." : $"{alreadyDone} were already done, so they were skipped.");

        sentences.AddRange(outcomes.Where(outcome => !outcome.Succeeded).Select(outcome => outcome.Message));
        if (made > 0) sentences.Add("Some changes show after you sign out and back in.");

        return string.Join(" ", sentences);
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs change) => OnSelectionChanged();

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(ReviewButtonText));
    }

    private static string TitleOf(DebloatGroup group) => group switch
    {
        DebloatGroup.AppsAndGames => "Apps and games",
        DebloatGroup.ArtificialIntelligence => "AI features",
        DebloatGroup.Privacy => "Privacy and data",
        DebloatGroup.AdsAndSuggestions => "Ads and suggestions",
        DebloatGroup.LocationAndSensors => "Location",
        _ => "Speed and background",
    };

    /// <summary>
    /// Store links are handed to Explorer so the Store opens as the signed-in person, not as administrator.
    /// Anything else is a Windows tool, started from the system folder.
    /// </summary>
    private static void Open(string target)
    {
        var startInfo = target.StartsWith("ms-windows-store:", StringComparison.Ordinal)
            ? new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), target)
            : new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, target));
        startInfo.UseShellExecute = true;

        try { Process.Start(startInfo)?.Dispose(); }
        catch (Win32Exception) { /* nothing opens; the screen already says what to look for */ }
    }
}
