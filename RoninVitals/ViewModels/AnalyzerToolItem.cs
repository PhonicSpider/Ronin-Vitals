using CommunityToolkit.Mvvm.ComponentModel;
using RoninVitals.Analyzer;

namespace RoninVitals.ViewModels;

/// <summary>A tool as the strip shows it: the tool plus whether it is the open one and whether it can be opened now.</summary>
public sealed partial class AnalyzerToolItem : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HelpText))]
    private bool _isAvailable;

    [ObservableProperty] private bool _isSelected;

    public AnalyzerToolItem(AnalyzerTool tool, bool isAvailable)
    {
        Tool = tool;
        _isAvailable = isAvailable;
    }

    public AnalyzerTool Tool { get; }
    public string Title => Tool.Title;
    public string Description => Tool.Description;
    public string IconPathData => Tool.IconPathData;

    /// <summary>The description, plus the reason when the tool can't be opened yet.</summary>
    public string HelpText => IsAvailable ? Tool.Description : $"{Tool.Description} Needs a finished scan first.";

    public override string ToString() => Tool.Title;
}
