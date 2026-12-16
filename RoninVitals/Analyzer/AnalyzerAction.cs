namespace RoninVitals.Analyzer;

/// <summary>What an action needs before it can be used.</summary>
public enum AnalyzerActionNeeds
{
    /// <summary>A finished scan.</summary>
    Scan,

    /// <summary>A file or folder picked in the results tree.</summary>
    Selection,
}

/// <summary>
/// One icon button under the path box: a quick action on the results, with no options of its own. What it does is decided by the
/// Analyzer screen's view model, which matches on <paramref name="Id"/>. A toggle stays pressed while its view is on.
/// </summary>
/// <param name="IconPathData">Geometry for the icon, a filled shape in a 24 by 24 box (see AnalyzerIcons).</param>
/// <param name="OpensToolId">The id of the tool tab this action jumps to, or null when it does something else.</param>
public sealed record AnalyzerAction(string Id, string Title, string Description, string IconPathData, AnalyzerActionNeeds Needs, bool IsToggle = false, string? OpensToolId = null)
{
    public override string ToString() => Title;
}
