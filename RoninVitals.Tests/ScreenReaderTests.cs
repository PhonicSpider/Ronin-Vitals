using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using RoninVitals.Models;
using RoninVitals.Modules;
using RoninVitals.Services;
using RoninVitals.ViewModels;
using RoninVitals.Views;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>What a screen reader is given: names for controls that show only pictures or several texts, headings, and one phrase per list row.</summary>
public class ScreenReaderTests
{
    [Theory]
    [InlineData(CheckStatus.Pass, "Disk activity is normal.", "Passed: Checking disk activity. Disk activity is normal.")]
    [InlineData(CheckStatus.Bad, "19 programs launch at startup.", "Problem found: Checking disk activity. 19 programs launch at startup.")]
    [InlineData(CheckStatus.Pending, "", "Waiting: Checking disk activity")]
    public void ACheckReadsAsOneSentence(CheckStatus status, string result, string expected) =>
        Assert.Equal(expected, CheckStatusNames.Describe(status, "Checking disk activity", result));

    [Fact]
    public void ACheckRowRenamesItselfWhenItsResultArrives()
    {
        var row = new CheckItemViewModel(new CheckDefinition { Label = "Checking memory", ScriptedStatus = CheckStatus.Pass, ResultText = "unused" });
        var changed = new List<string?>();
        row.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.Equal("Waiting: Checking memory", row.AccessibleName);

        row.Status = CheckStatus.Warn;
        row.ResultText = "RAM is nearly full.";

        Assert.Equal("Needs a look: Checking memory. RAM is nearly full.", row.AccessibleName);
        Assert.Equal(row.AccessibleName, row.ToString());
        Assert.Contains(nameof(CheckItemViewModel.AccessibleName), changed);
    }

    [Fact]
    public void ListItemsAreNamedByTheirTextNotTheirClass()
    {
        var entry = new ActionLogEntry { Description = "Cleared temp files", Timestamp = DateTime.Today.AddHours(9), Note = "" };
        var group = new VendorGroupViewModel { VendorName = "Intel", Rows = [] };
        var card = new ModuleCard("Command console", "Run commands", "M0,0", () => new object());

        Assert.Contains("Cleared temp files", entry.ToString());
        Assert.Equal("Intel", group.ToString());
        Assert.Equal("Command console", card.ToString());
        Assert.Equal("ls", new ConsoleLine(ConsoleLineKind.Command, "ls").ToString());
    }

    [Fact]
    public void EveryScreenHeadlineIsAHeading() => UiThread.Run(() =>
    {
        var headline = (Style)Application.Current.FindResource("Vitals.Text.Headline");

        var level = headline.Setters.OfType<Setter>().Single(setter => setter.Property == AutomationProperties.HeadingLevelProperty).Value;

        Assert.Equal(AutomationHeadingLevel.Level1, level);
    });

    [Fact]
    public void AHeadlineCanShowItsFocusRectangleWithoutThrowing() => UiThread.Run(() =>
    {
        var headline = new TextBlock { Style = (Style)Application.Current.FindResource("Vitals.Text.Headline") };

        Assert.IsType<Style>(headline.FocusVisualStyle);
    });

    [Fact]
    public void EveryButtonOnTheHomeScreenHasAName() => UiThread.Run(() =>
    {
        var buttons = AllButtons(new HomeView()).ToList();

        Assert.Equal(11, buttons.Count);
        Assert.All(buttons, button => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)), "a home tile has no name"));
    });

    [Fact]
    public void ADebloatLineCarriesItsRiskAndWhatYouLoseOnTheCheckBox()
    {
        var row = new DebloatRowViewModel(DebloatCatalog.Items.First(item => item.NeedsCare));

        Assert.StartsWith("Check first.", row.AccessibleDescription);
        Assert.Contains("You lose:", row.AccessibleDescription);
    }

    [Fact]
    public void AnAnnouncingTextBlockIsNotKeptAliveByTheHelper()
    {
        var reference = UiThread.Run(() =>
        {
            var textBlock = new TextBlock();
            LiveRegion.SetAnnounces(textBlock, true);
            textBlock.Text = "changed";
            return new WeakReference(textBlock);
        });

        for (var attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            UiThread.Run(() => { });
        }

        Assert.False(reference.IsAlive);
    }

    [Fact]
    public void EveryButtonOnTheAnalyzerScreenHasAName() => UiThread.Run(() =>
    {
        // Bound, because the log button's name comes from its state.
        var model = new AnalyzerViewModel(() => { }, scanner: null!, () => [], () => null, _ => { });
        var view = new AnalyzerView { DataContext = model };
        view.Measure(new Size(900, 640));
        view.Arrange(new Rect(0, 0, 900, 640));
        view.UpdateLayout();
        var buttons = AllButtons(view).ToList();

        Assert.NotEmpty(buttons);
        Assert.All(buttons, button => Assert.False(
            string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)) && button.Content is not string { Length: > 0 },
            "an Analyzer button has no name"));
    });

    [Fact]
    public void TheAnalyzerHeadlineIsAHeadingAndThePathBoxHasAName() => UiThread.Run(() =>
    {
        var view = new AnalyzerView();

        var headline = (TextBlock)view.FindName("Headline");
        var pathBox = (ComboBox)view.FindName("PathBox");

        Assert.Same(Application.Current.FindResource("Vitals.Text.Headline"), headline.Style);
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(pathBox)));
        Assert.True(pathBox.IsEditable);
    });

    [Fact]
    public void TheAnalyzerLogIsANamedListAndNotALiveRegion() => UiThread.Run(() =>
    {
        var view = new AnalyzerView();

        var log = (ListBox)view.FindName("LogList");

        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(log)));
        Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(log));
    });

    private static IEnumerable<Button> AllButtons(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is Button button) yield return button;
            foreach (var nested in AllButtons(child)) yield return nested;
        }
    }
}
