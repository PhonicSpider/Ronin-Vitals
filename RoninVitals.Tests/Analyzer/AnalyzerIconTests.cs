using System.Windows.Media;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

/// <summary>The icons are drawn as filled shapes in a 24 by 24 box so one brush colours them all, whatever the source drawing used.</summary>
public class AnalyzerIconTests
{
    private const double BoxSize = 24;
    private const double Slack = 0.5;

    public static IEnumerable<object[]> Icons() =>
        AnalyzerActionCatalog.All.Select(action => new object[] { action.Title, action.IconPathData })
            .Concat(AnalyzerToolCatalog.All.Select(tool => new object[] { tool.Title, tool.IconPathData }));

    [Theory]
    [MemberData(nameof(Icons))]
    public void AnIconIsAFilledShapeThatHasAreaAndFitsTheBox(string title, string pathData)
    {
        var geometry = Geometry.Parse(pathData);

        Assert.True(geometry.GetArea() > 4, $"{title} is a bare line, not a filled shape, so it would draw nothing when filled");
        Assert.InRange(geometry.Bounds.Left, -Slack, BoxSize + Slack);
        Assert.InRange(geometry.Bounds.Top, -Slack, BoxSize + Slack);
        Assert.InRange(geometry.Bounds.Right, -Slack, BoxSize + Slack);
        Assert.InRange(geometry.Bounds.Bottom, -Slack, BoxSize + Slack);
    }

    [Fact]
    public void TheDeleteIconIsReadyForTheDeleteToolEvenThoughNothingUsesItYet() =>
        Assert.True(Geometry.Parse(AnalyzerIcons.Delete).GetArea() > 4);
}
