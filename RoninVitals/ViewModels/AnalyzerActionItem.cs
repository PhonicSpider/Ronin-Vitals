using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Analyzer;

namespace RoninVitals.ViewModels;

/// <summary>An action as its button shows it: the action, whether it can be used now, and for a toggle whether it is on.</summary>
public sealed partial class AnalyzerActionItem : ObservableObject
{
    private readonly Func<bool, Task>? _whenToggled;
    private bool _isResetting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HelpText))]
    private bool _isAvailable;

    [ObservableProperty] private bool _isChecked;

    /// <param name="run">What a plain button does. Unused by a toggle.</param>
    /// <param name="whenToggled">What a toggle does when it is switched, given whether it is now on. Unused by a plain button.</param>
    public AnalyzerActionItem(AnalyzerAction action, Action run, Func<bool, Task>? whenToggled = null)
    {
        Action = action;
        _whenToggled = whenToggled;
        RunCommand = new RelayCommand(run, () => IsAvailable);
    }

    public AnalyzerAction Action { get; }
    public string Title => Action.Title;
    public string Description => Action.Description;
    public string IconPathData => Action.IconPathData;
    public bool IsToggle => Action.IsToggle;
    public IRelayCommand RunCommand { get; }

    /// <summary>Completes when what a switch started has finished. A toggle that has to look through the whole scan takes a moment.</summary>
    public Task Completion { get; private set; } = Task.CompletedTask;

    /// <summary>The description, plus the reason when the action can't be used yet.</summary>
    public string HelpText => IsAvailable ? Description : $"{Description} {Action.Needs switch
    {
        AnalyzerActionNeeds.Selection => "Needs a file or folder picked in the results first.",
        _ => "Needs a finished scan first.",
    }}";

    /// <summary>Turns a toggle off without doing what switching it off would do, for when the view was reset by a new scan.</summary>
    public void ResetToOff()
    {
        _isResetting = true;
        try
        {
            IsChecked = false;
        }
        finally
        {
            _isResetting = false;
        }
    }

    partial void OnIsAvailableChanged(bool value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnIsCheckedChanged(bool value)
    {
        if (!_isResetting) Completion = _whenToggled?.Invoke(value) ?? Task.CompletedTask;
    }

    public override string ToString() => Action.Title;
}
