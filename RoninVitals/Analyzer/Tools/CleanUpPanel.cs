using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Analyzer.Tools;

/// <summary>One of the views inside the Clean-up tool.</summary>
public sealed record CleanUpView(string Label, Func<AnalyzerPanelBase> Open)
{
    public override string ToString() => Label;
}

/// <summary>Gathers the places worth looking at to free space: Windows' own, Downloads and big stores. Each view is built when first picked.</summary>
public sealed partial class CleanUpPanel : AnalyzerPanelBase
{
    private readonly Dictionary<CleanUpView, AnalyzerPanelBase> _opened = [];

    [ObservableProperty] private CleanUpView _selectedView;
    [ObservableProperty] private AnalyzerPanelBase _currentPanel = null!;

    public CleanUpPanel(AnalyzerContext context, Func<string, long?>? restorePointBytes = null) : base(context, "Clean-up")
    {
        Views =
        [
            new("Windows", () => new WindowsSpacePanel(context, restorePointBytes)),
            new("Downloads", () => new DownloadsPanel(context)),
            new("Big stores", () => new BigStoresPanel(context)),
        ];
        _selectedView = Views[0];
        Show(_selectedView);
    }

    public IReadOnlyList<CleanUpView> Views { get; }

    partial void OnSelectedViewChanged(CleanUpView? oldValue, CleanUpView newValue)
    {
        if (newValue is null) SelectedView = oldValue!;
        else Show(newValue);
    }

    private void Show(CleanUpView view)
    {
        if (!_opened.TryGetValue(view, out var panel)) _opened[view] = panel = view.Open();

        CurrentPanel = panel;
        Loading = panel.Loading;
    }
}
