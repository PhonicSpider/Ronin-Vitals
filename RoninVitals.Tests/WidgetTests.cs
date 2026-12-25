using System.IO;
using System.Windows;
using RoninVitals.Services;
using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

public class WidgetTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("widget-tests").FullName;
    private static readonly Rect Screen = new(0, 0, 1920, 1040);
    private static readonly Size Widget = new(270, 400);

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void WithNothingSavedItStartsTopRight() =>
        Assert.Equal(new Point(1920 - 270 - 12, 12), WidgetPlacement.Place(null, Screen, Screen, Widget));

    [Fact]
    public void APlaceOnAScreenThatIsGoneGoesBackToTheCorner() =>
        Assert.Equal(new Point(1638, 12), WidgetPlacement.Place(new(5000, 100, WidgetCorner.None), Screen, Screen, Widget));

    [Fact]
    public void ADraggedPlaceIsKept() =>
        Assert.Equal(new Point(300, 200), WidgetPlacement.Place(new(300, 200, WidgetCorner.None), Screen, Screen, Widget));

    [Fact]
    public void PinningGoesRoundAllFourCorners()
    {
        var corner = WidgetCorner.None;
        var seen = new List<WidgetCorner>();
        for (var press = 0; press < 5; press++) seen.Add(corner = WidgetPlacement.NextCorner(corner));

        Assert.Equal([WidgetCorner.TopRight, WidgetCorner.TopLeft, WidgetCorner.BottomLeft, WidgetCorner.BottomRight, WidgetCorner.TopRight], seen);
    }

    [Fact]
    public void ThePlaceIsSavedAndReadBack()
    {
        var store = new WidgetPositionStore(Path.Combine(_folder, "widget.json"));

        Assert.Null(store.Save(new(10, 20, WidgetCorner.BottomLeft)));

        Assert.Equal((new WidgetPosition(10, 20, WidgetCorner.BottomLeft), (string?)null), store.Load());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"Left\":1,\"Top\":2,\"Corner\":99}")]
    public void ADamagedPlaceSaysSo(string text)
    {
        var path = Path.Combine(_folder, "widget.json");
        File.WriteAllText(path, text);

        var (position, problem) = new WidgetPositionStore(path).Load();

        Assert.Null(position);
        Assert.Contains("damaged", problem);
    }

    [Fact]
    public void APlaceThatCannotBeWrittenSaysWhy() =>
        Assert.Contains("can't be remembered", new WidgetPositionStore(_folder).Save(new(0, 0, WidgetCorner.None)));

    [Fact]
    public void ARemovedDriveKeepsItsLineAndSaysWhy()
    {
        var names = new List<string> { "C:" };
        var removed = false;
        var widget = new WidgetViewModel([], () => names, _ => removed ? new(0, "not ready", "Removed.") : new(70, "70% used"), () => "00:00:00:01", () => { }, () => { });
        names.Clear();
        removed = true;

        widget.Sample();

        var row = Assert.Single(widget.Drives);
        Assert.Equal((0d, "Removed."), (row.Percent, row.Problem));
    }

    [Fact]
    public void ADrivePluggedInGetsALine()
    {
        var names = new List<string> { "C:" };
        var widget = new WidgetViewModel([], () => names, _ => new(1, "1% used"), () => "", () => { }, () => { });
        names.Add("E:");

        widget.Sample();

        Assert.Equal(["Disk C:", "Disk E:"], widget.Drives.Select(row => row.Label));
    }

    [Fact]
    public async Task AMissingGraphicsCounterSaysWhy()
    {
        var gpu = new GpuLoadSampler(() => null);
        gpu.Sample();
        await gpu.Refreshing;

        Assert.Contains("graphics counters", gpu.Sample().Problem);
    }
}
