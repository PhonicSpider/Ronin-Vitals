using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using RoninVitals.Services;
using RoninVitals.Views;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>
/// A missing or misspelled resource key only fails when a screen is created, which a build never catches. These create the
/// screens against the app's real styles on a UI thread, so such a mistake fails here instead of at start-up.
/// </summary>
public class XamlLoadTests
{
    [Fact]
    public void TheSharedStylesLoad() => UiThread.Run(() =>
    {
        Assert.True(Application.Current.TryFindResource("Vitals.FocusVisual") is Style);
        Assert.True(Application.Current.TryFindResource("Vitals.PrimaryButton") is Style);
    });

    [Fact]
    public void TheSymptomsScreenLoads() => UiThread.Run(() => Assert.NotNull(new SymptomsView()));

    [Fact]
    public void TheAnalyzerScreenLoads() => UiThread.Run(() => Assert.NotNull(new AnalyzerView()));

    [Fact]
    public void TheHomeScreenLoads() => UiThread.Run(() => Assert.NotNull(new HomeView()));

    [Fact]
    public void TheWhatsNewScreenLoadsAndShowsTheNotes() => UiThread.Run(() =>
    {
        var content = new WhatsNewContent(new Version(0, 4, 1), "## Fixed\n- **Bold** and `code`\n- [Docs](https://github.com/PhonicSpider/Ronin-Vitals)", "https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.1");

        var window = new WhatsNewWindow(content);
        var panel = (StackPanel)window.FindName("NotesPanel");

        Assert.Equal(3, panel.Children.Count);
        Assert.Equal("Ronin Vitals 0.4.1", ((TextBlock)window.FindName("HeadingText")).Text);
    });

    [Fact]
    public void OnlyGitHubLinksInTheNotesAreClickable() => UiThread.Run(() =>
    {
        var panel = new StackPanel();
        MarkdownRenderer.Fill(panel, MarkdownParser.Parse("[ok](https://github.com/PhonicSpider/Ronin-Vitals) and [bad](https://evil.example/x) and [file](file:///C:/Windows/notepad.exe)"));

        var inlines = ((TextBlock)panel.Children[0]).Inlines;
        var clickable = inlines.OfType<Hyperlink>().Select(link => link.NavigateUri.AbsoluteUri).ToList();

        Assert.Equal(["https://github.com/PhonicSpider/Ronin-Vitals"], clickable);
    });

    [Fact]
    public void TheDebloatScreenLoads() => UiThread.Run(() => Assert.NotNull(new DebloatView()));
}
