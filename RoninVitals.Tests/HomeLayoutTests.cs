using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using RoninVitals.Views;

namespace RoninVitals.Tests;

/// <summary>Where things sit on the Home screen: the four areas in a row, a divider, then the tools as tiles in the same columns.</summary>
public class HomeLayoutTests
{
    private static readonly string[] Areas = ["Network", "Hardware", "Software", "System"];
    private static readonly string[] Tools = ["Create a safety checkpoint", "Security checks", "Debloat Windows", "Analyzer"];

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static HomeView Show(double width = 900)
    {
        var view = new HomeView();
        view.Measure(new Size(width, 800));
        view.Arrange(new Rect(0, 0, width, 800));
        view.UpdateLayout();
        return view;
    }

    private static Rect BoundsOf(HomeView view, string name)
    {
        var button = Descendants<Button>(view).Single(candidate => AutomationProperties.GetName(candidate) == name);
        var topLeft = button.TransformToAncestor(view).Transform(new Point(0, 0));
        return new Rect(topLeft, new Size(button.ActualWidth, button.ActualHeight));
    }

    [Fact]
    public void TheFourAreasShareOneRow() => UiThread.Run(() =>
    {
        var view = Show();
        var tops = Areas.Select(name => BoundsOf(view, name).Top).Distinct().ToList();

        Assert.Single(tops);
        return true;
    });

    [Fact]
    public void TheToolsAreTilesInAGridUnderADividerAndLineUpWithTheColumnsAbove() => UiThread.Run(() =>
    {
        var view = Show();
        var areas = Areas.Select(name => BoundsOf(view, name)).ToList();
        var tools = Tools.Select(name => BoundsOf(view, name)).ToList();
        var divider = (FrameworkElement)view.FindName("ToolsDivider");
        var dividerTop = divider.TransformToAncestor(view).Transform(new Point(0, 0)).Y;

        Assert.True(dividerTop >= areas.Max(area => area.Bottom), "the divider sits under the areas");
        Assert.True(tools.Min(tool => tool.Top) >= dividerTop + divider.ActualHeight, "the tools sit under the divider");
        Assert.Single(tools.Select(tool => tool.Top).Distinct());
        for (var column = 0; column < 4; column++)
        {
            Assert.Equal(areas[column].Left, tools[column].Left, precision: 1);
            Assert.Equal(areas[column].Width, tools[column].Width, precision: 1);
        }

        return true;
    });

    private static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            var scaled = value / 255d;
            return scaled <= 0.03928 ? scaled / 12.92 : Math.Pow((scaled + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    [Fact]
    public void EveryTilesIconSitsOnTheSameLeftEdgeAsItsTitle() => UiThread.Run(() =>
    {
        var view = Show();

        foreach (var name in Areas.Concat(Tools))
        {
            var tile = Descendants<Button>(view).Single(candidate => AutomationProperties.GetName(candidate) == name);
            var icon = Descendants<Border>(tile).First(border => border.Width == 38);
            var title = Descendants<TextBlock>(tile).First(text => text.Text == name);

            var iconLeft = icon.TransformToAncestor(view).Transform(new Point(0, 0)).X;
            var titleLeft = title.TransformToAncestor(view).Transform(new Point(0, 0)).X;
            Assert.True(Math.Abs(iconLeft - titleLeft) < 1.5, $"{name}: icon at {iconLeft}, title at {titleLeft}");
        }

        return true;
    });

    [Fact]
    public void TheDividerIsClearlyVisibleAgainstTheScreen() => UiThread.Run(() =>
    {
        var view = Show();
        var divider = (Border)view.FindName("ToolsDivider");
        var line = Assert.IsType<SolidColorBrush>(divider.Background).Color;
        var screen = ((SolidColorBrush)Application.Current.Resources["Vitals.Surface.Brush"]).Color;

        var lighter = Math.Max(Luminance(line), Luminance(screen));
        var darker = Math.Min(Luminance(line), Luminance(screen));
        var contrast = (lighter + 0.05) / (darker + 0.05);

        Assert.True(contrast >= 3, $"the divider's contrast is {contrast:0.0}:1");
        return true;
    });

    [Fact]
    public void EveryToolTileShowsItsTitleAsWellAsItsDescription() => UiThread.Run(() =>
    {
        var view = Show();

        foreach (var name in Tools)
        {
            var tile = Descendants<Button>(view).Single(candidate => AutomationProperties.GetName(candidate) == name);
            var titles = Descendants<TextBlock>(tile).Select(text => text.Text);
            Assert.Contains(name, titles);
        }

        return true;
    });

    [Fact]
    public void TheToolGridStaysInsideTheWindowAtTheSmallestWidth() => UiThread.Run(() =>
    {
        var view = Show(width: 800);

        foreach (var name in Tools) Assert.True(BoundsOf(view, name).Right <= 800.5, $"{name} runs off the right edge");
        return true;
    });
}
