using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Models;
using RoninVitals.Modules;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    private readonly Action<SectionKey> _navigateToSection;
    private readonly Action _navigateToDrivers;
    private readonly Action<ModuleCard> _openModuleCard;
    private readonly Action _navigateToDebloat;
    private readonly Action _navigateToAnalyzer;

    public HomeViewModel(
        Action<SectionKey> navigateToSection,
        Action navigateToDrivers,
        IReadOnlyList<ModuleCard>? moduleCards = null,
        Action<ModuleCard>? openModuleCard = null,
        Action? navigateToDebloat = null,
        Func<Task<string?>>? describeRecentRestorePoint = null,
        Action? navigateToAnalyzer = null,
        IReadOnlyList<string>? addOnProblems = null,
        Action? openSettings = null,
        Action? openDocuments = null,
        Action? openWidget = null)
    {
        _openWidget = openWidget ?? (() => { });
        AddOnNotice = string.Join(" ", addOnProblems ?? []);
        _openSettings = openSettings ?? (() => { });
        _openDocuments = openDocuments ?? (() => { });
        _navigateToSection = navigateToSection;
        _navigateToDrivers = navigateToDrivers;
        _openModuleCard = openModuleCard ?? (_ => { });
        _navigateToDebloat = navigateToDebloat ?? (() => { });
        _navigateToAnalyzer = navigateToAnalyzer ?? (() => { });
        ModuleCards = moduleCards ?? [];
        _describeRecentRestorePoint = describeRecentRestorePoint;
        _ = LoadEarlierRestorePointNoticeAsync();
    }

    private readonly Func<Task<string?>>? _describeRecentRestorePoint;

    private async Task LoadEarlierRestorePointNoticeAsync() =>
        EarlierRestorePointNotice = _describeRecentRestorePoint is null ? null : await _describeRecentRestorePoint();

    /// <summary>Says why an add-on in the Plugins folder isn't showing. Empty when nothing was skipped.</summary>
    public string AddOnNotice { get; }

    public bool HasAddOnNotice => AddOnNotice.Length > 0;

    private readonly Action _openSettings;
    private readonly Action _openDocuments;

    private readonly Action _openWidget;

    [RelayCommand]
    private void OpenWidget() => _openWidget();

    public string VersionText { get; } = "v" + AppUpdateService.CurrentVersion.ToString(3);

    [RelayCommand]
    private void OpenSettings() => _openSettings();

    [RelayCommand]
    private void OpenDocuments() => _openDocuments();

    /// <summary>Cards supplied by optional modules, shown after the built-in tiles. Empty when no module is installed.</summary>
    public IReadOnlyList<ModuleCard> ModuleCards { get; }

    public bool HasModuleCards => ModuleCards.Count > 0;

    [ObservableProperty] private bool _restorePointInProgress;
    [ObservableProperty] private string _restorePointMessage = string.Empty;

    [ObservableProperty] private string? _earlierRestorePointNotice;

    public bool HasEarlierRestorePointNotice => EarlierRestorePointNotice is not null;

    partial void OnEarlierRestorePointNoticeChanged(string? value) => OnPropertyChanged(nameof(HasEarlierRestorePointNotice));

    public bool HasRestorePointMessage => RestorePointMessage.Length > 0;

    partial void OnRestorePointMessageChanged(string value) => OnPropertyChanged(nameof(HasRestorePointMessage));

    [RelayCommand]
    private void OpenSection(SectionKey key) => _navigateToSection(key);

    [RelayCommand]
    private void OpenDrivers() => _navigateToDrivers();

    [RelayCommand]
    private void OpenModuleCard(ModuleCard card) => _openModuleCard(card);

    [RelayCommand]
    private void OpenDebloat() => _navigateToDebloat();

    [RelayCommand]
    private void OpenAnalyzer() => _navigateToAnalyzer();

    /// <summary>
    /// A standalone safety checkpoint, independent of any fix. Uses the same ConfirmationRequired path a risky fix would.
    /// </summary>
    /// <summary>Stays enabled while it works: a disabled button loses keyboard focus. The guard below stops a second press.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task CreateRestorePoint()
    {
        if (RestorePointInProgress) return;

        RestorePointInProgress = true;
        RestorePointMessage = string.Empty;
        try
        {
            var outcome = await SafeFixService.ApplyAsync(
                "Manual restore point",
                FixTier.ConfirmationRequired,
                apply: () => Task.FromResult(true));

            RestorePointMessage = outcome.Message;
        }
        finally
        {
            RestorePointInProgress = false;
        }

        await LoadEarlierRestorePointNoticeAsync(); // a point was probably just made, so the note changes
    }
}
