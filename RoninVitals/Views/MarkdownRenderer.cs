using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using RoninVitals.Services;

namespace RoninVitals.Views;

/// <summary>Turns parsed release notes into the app's own text styles. Links open only when WhatsNewRules allows the address.</summary>
public static class MarkdownRenderer
{
    private const double ListIndentPerLevel = 18;
    private const double ListMarkerWidth = 22;

    public static void Fill(Panel panel, IEnumerable<MarkdownBlock> blocks)
    {
        panel.Children.Clear();
        foreach (var block in blocks) panel.Children.Add(Build(block));
    }

    private static UIElement Build(MarkdownBlock block) => block switch
    {
        HeadingBlock heading => BuildHeading(heading),
        ListItemBlock item => BuildListItem(item),
        CodeBlock code => BuildCode(code),
        RuleBlock => new Border { Height = 1, Margin = new Thickness(0, 12, 0, 12), Background = Brush("Vitals.Border.Brush") },
        ParagraphBlock paragraph => BuildParagraph(paragraph.Content),
        _ => new TextBlock(),
    };

    private static TextBlock BuildParagraph(IReadOnlyList<InlineRun> content)
    {
        var text = new TextBlock { Style = (Style)Application.Current.FindResource("Vitals.Text.Body"), Foreground = Brush("Vitals.Text.Brush"), Margin = new Thickness(0, 0, 0, 10) };
        AddRuns(text, content);
        return text;
    }

    private static TextBlock BuildHeading(HeadingBlock heading)
    {
        var isTopLevel = heading.Level <= 2;
        var text = new TextBlock
        {
            Style = (Style)Application.Current.FindResource(isTopLevel ? "Vitals.Text.CardTitle" : "Vitals.Text.Body"),
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("Vitals.Text.Brush"),
            Margin = new Thickness(0, isTopLevel ? 12 : 8, 0, 8),
        };
        AutomationProperties.SetHeadingLevel(text, heading.Level <= 2 ? AutomationHeadingLevel.Level2 : AutomationHeadingLevel.Level3);
        AddRuns(text, heading.Content);
        return text;
    }

    private static UIElement BuildListItem(ListItemBlock item)
    {
        var row = new Grid { Margin = new Thickness(item.Depth * ListIndentPerLevel, 0, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ListMarkerWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var marker = new TextBlock { Text = item.Marker, Style = (Style)Application.Current.FindResource("Vitals.Text.Body"), Foreground = Brush("Vitals.Teal.Brush") };
        var content = BuildParagraph(item.Content);
        content.Margin = new Thickness(0);
        Grid.SetColumn(content, 1);
        row.Children.Add(marker);
        row.Children.Add(content);
        return row;
    }

    private static UIElement BuildCode(CodeBlock code) => new Border
    {
        Background = Brush("Vitals.Surface2.Brush"),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(12, 8, 12, 8),
        Margin = new Thickness(0, 2, 0, 10),
        Child = new TextBlock
        {
            Text = code.Text,
            Style = (Style)Application.Current.FindResource("Vitals.Text.Mono"),
            TextWrapping = TextWrapping.Wrap,
        },
    };

    private static void AddRuns(TextBlock target, IEnumerable<InlineRun> runs)
    {
        foreach (var run in runs) target.Inlines.Add(BuildRun(run));
    }

    private static Inline BuildRun(InlineRun run)
    {
        var text = new Run(run.Text);
        if (run.Style.HasFlag(InlineStyle.Bold)) text.FontWeight = FontWeights.SemiBold;
        if (run.Style.HasFlag(InlineStyle.Italic)) text.FontStyle = FontStyles.Italic;
        if (run.Style.HasFlag(InlineStyle.Code))
        {
            text.FontFamily = (FontFamily)Application.Current.FindResource("Vitals.Font.Mono");
            text.Background = Brush("Vitals.Surface3.Brush");
        }

        if (run.LinkUrl is null) return text;

        text.Foreground = Brush("Vitals.Teal.Brush");
        if (!WhatsNewRules.IsOpenableLink(run.LinkUrl))
        {
            text.ToolTip = run.LinkUrl; // not opened from here: shown as text with its address on hover
            return text;
        }

        var link = new Hyperlink(text) { NavigateUri = new Uri(run.LinkUrl), ToolTip = run.LinkUrl };
        link.RequestNavigate += (_, args) => OpenInBrowser(args.Uri.AbsoluteUri);
        return link;
    }

    public static void OpenInBrowser(string url)
    {
        if (WhatsNewRules.IsOpenableLink(url)) WebLinkLauncher.Open(url);
    }

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
}
