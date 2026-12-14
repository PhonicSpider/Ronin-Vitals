namespace RoninVitals.Analyzer;

/// <summary>Every tool the Analyzer offers. Add a tool by adding it here and a DataTemplate for its panel in AnalyzerToolTemplates.xaml.</summary>
public static class AnalyzerToolCatalog
{
    public static IReadOnlyList<AnalyzerTool> All { get; } = [];
}
