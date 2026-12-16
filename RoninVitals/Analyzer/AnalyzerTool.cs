namespace RoninVitals.Analyzer;

/// <summary>
/// One tool in the Analyzer's strip. <paramref name="CreatePanel"/> returns the object shown in the right-hand pane; the tool's
/// author adds a DataTemplate for that object to AnalyzerToolTemplates.xaml, so the screen itself never changes.
/// </summary>
/// <param name="IconPathData">Geometry for the icon, a filled shape in a 24 by 24 box (see AnalyzerIcons).</param>
/// <param name="NeedsScan">True when the tool works on a finished scan and can't be opened before one.</param>
public sealed record AnalyzerTool(string Id, string Title, string Description, string IconPathData, bool NeedsScan, Func<AnalyzerContext, object> CreatePanel)
{
    public override string ToString() => Title;
}
