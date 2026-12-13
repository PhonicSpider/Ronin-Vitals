using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class MarkdownParserTests
{
    private const string ReleaseBody = """
        Ronin Vitals now has a 32-bit build.

        ## What's new

        - **32-bit Windows.** There is now a `win-x86` package.
        - **Managed PCs.** Set `RONINVITALS_SKIP_UPDATE_CHECK` to `1`.
          Still works: `--skip-update-check`.

        ## Download

        Download `RoninVitals-0.4.0-win-x64.zip` and run it.

        - win-x64: `dca8b4f0`
        """;

    private static string Plain(IEnumerable<InlineRun> runs) => string.Concat(runs.Select(run => run.Text));

    [Fact]
    public void ARealReleaseBodyBecomesParagraphsHeadingsAndBullets()
    {
        var blocks = MarkdownParser.Parse(ReleaseBody);

        Assert.IsType<ParagraphBlock>(blocks[0]);
        var heading = Assert.IsType<HeadingBlock>(blocks[1]);
        Assert.Equal(2, heading.Level);
        Assert.Equal("What's new", Plain(heading.Content));
        Assert.Equal(2, blocks.OfType<ListItemBlock>().Count(item => Plain(item.Content).StartsWith("32-bit") || Plain(item.Content).StartsWith("Managed")));
    }

    [Fact]
    public void ABulletContinuedOnTheNextLineStaysOneBullet()
    {
        var item = MarkdownParser.Parse(ReleaseBody).OfType<ListItemBlock>().Single(found => Plain(found.Content).StartsWith("Managed"));

        Assert.Contains("Still works: --skip-update-check.", Plain(item.Content));
    }

    [Fact]
    public void BoldAndCodeKeepTheirStyleAndLoseTheirMarks()
    {
        var item = MarkdownParser.Parse("- **32-bit Windows.** Uses `win-x86` now").OfType<ListItemBlock>().Single();

        Assert.Equal(InlineStyle.Bold, item.Content[0].Style);
        Assert.Equal("32-bit Windows.", item.Content[0].Text);
        Assert.Equal(InlineStyle.Code, item.Content.Single(run => run.Text == "win-x86").Style);
        Assert.DoesNotContain("*", Plain(item.Content));
        Assert.DoesNotContain("`", Plain(item.Content));
    }

    [Fact]
    public void ALinkKeepsItsLabelAndAddress()
    {
        var paragraph = Assert.IsType<ParagraphBlock>(MarkdownParser.Parse("See [the notes](https://github.com/PhonicSpider/Ronin-Vitals/releases) for more.").Single());

        var link = paragraph.Content.Single(run => run.LinkUrl is not null);
        Assert.Equal("the notes", link.Text);
        Assert.Equal("https://github.com/PhonicSpider/Ronin-Vitals/releases", link.LinkUrl);
    }

    [Fact]
    public void ABareWebAddressBecomesALinkWithoutTheTrailingFullStop()
    {
        var paragraph = Assert.IsType<ParagraphBlock>(MarkdownParser.Parse("Go to https://github.com/PhonicSpider/Ronin-Vitals.").Single());

        Assert.Equal("https://github.com/PhonicSpider/Ronin-Vitals", paragraph.Content.Single(run => run.LinkUrl is not null).LinkUrl);
    }

    [Fact]
    public void NumberedListsKeepTheirNumbers()
    {
        var items = MarkdownParser.Parse("1. First\n2. Second").OfType<ListItemBlock>().ToList();

        Assert.Equal(["1.", "2."], items.Select(item => item.Marker));
    }

    [Fact]
    public void ANestedBulletIsIndented()
    {
        var items = MarkdownParser.Parse("- Outer\n  - Inner").OfType<ListItemBlock>().ToList();

        Assert.Equal(0, items[0].Depth);
        Assert.Equal(1, items[1].Depth);
    }

    [Fact]
    public void AFencedCodeBlockIsKeptAsItIsWrittenAndNotReadAsMarkdown()
    {
        var code = Assert.IsType<CodeBlock>(MarkdownParser.Parse("```\n**not bold**\n- not a bullet\n```").Single());

        Assert.Equal("**not bold**\n- not a bullet", code.Text);
    }

    [Fact]
    public void AnUnclosedCodeFenceStillShowsItsText()
    {
        var code = Assert.IsType<CodeBlock>(MarkdownParser.Parse("```\nrun this").Single());

        Assert.Equal("run this", code.Text);
    }

    [Fact]
    public void HtmlIsShownAsTextAndNeverInterpreted()
    {
        var paragraph = Assert.IsType<ParagraphBlock>(MarkdownParser.Parse("<script>alert(1)</script> <b>hi</b>").Single());

        Assert.Equal("<script>alert(1)</script> <b>hi</b>", Plain(paragraph.Content));
        Assert.All(paragraph.Content, run => Assert.Null(run.LinkUrl));
    }

    [Fact]
    public void AnImageIsShownAsItsDescription()
    {
        var paragraph = Assert.IsType<ParagraphBlock>(MarkdownParser.Parse("![the new screen](https://example.com/a.png)").Single());

        Assert.Equal("the new screen", Plain(paragraph.Content));
    }

    [Fact]
    public void AnUnderscoreInsideAWordIsNotItalic()
    {
        var paragraph = Assert.IsType<ParagraphBlock>(MarkdownParser.Parse("Set RONINVITALS_SKIP_UPDATE_CHECK to 1").Single());

        Assert.Equal("Set RONINVITALS_SKIP_UPDATE_CHECK to 1", Plain(paragraph.Content));
        Assert.All(paragraph.Content, run => Assert.Equal(InlineStyle.Plain, run.Style));
    }

    [Fact]
    public void AStrayMarkerIsKeptAsText()
    {
        var paragraph = Assert.IsType<ParagraphBlock>(MarkdownParser.Parse("5 * 3 and **unfinished").Single());

        Assert.Equal("5 * 3 and **unfinished", Plain(paragraph.Content));
    }

    [Fact]
    public void ARuleBecomesARuleBlock() =>
        Assert.IsType<RuleBlock>(MarkdownParser.Parse("Above\n\n---\n\nBelow")[1]);

    [Fact]
    public void ATableIsShownAsPlainRowsWithoutItsDividerLine()
    {
        var table = Assert.IsType<CodeBlock>(MarkdownParser.Parse("| Name | Hash |\n| --- | --- |\n| x64 | abc |").Single());

        Assert.Equal("Name  |  Hash\nx64  |  abc", table.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void NothingToShowGivesNoBlocks(string? text) => Assert.Empty(MarkdownParser.Parse(text));

    [Fact]
    public void WindowsLineEndingsReadTheSameAsUnixOnes() =>
        Assert.Equal(MarkdownParser.Parse("- one\n- two").Count, MarkdownParser.Parse("- one\r\n- two").Count);

    [Fact]
    public void ALinkWithinReachStillWorksInLongText()
    {
        var paragraph = Assert.IsType<ParagraphBlock>(MarkdownParser.Parse(new string('x', 900) + " [a link](https://github.com/PhonicSpider) end").Single());

        Assert.Equal("a link", paragraph.Content.Single(run => run.LinkUrl is not null).Text);
    }

    [Fact]
    public void ASharpAtTheEndOfAHeadingIsPartOfTheHeading()
    {
        var heading = Assert.IsType<HeadingBlock>(MarkdownParser.Parse("## Support for C#").Single());

        Assert.Equal("Support for C#", Plain(heading.Content));
    }

    [Fact]
    public void ClosingHashMarksAfterASpaceAreDropped()
    {
        var heading = Assert.IsType<HeadingBlock>(MarkdownParser.Parse("## Fixed ##").Single());

        Assert.Equal("Fixed", Plain(heading.Content));
    }

    [Fact]
    public void HtmlCommentsAreHiddenLikeOnGitHub()
    {
        var blocks = MarkdownParser.Parse("Visible <!-- hidden note --> text\n\n<!--\nwhole block\n-->\n\nAfter");

        Assert.Equal("Visible  text", Plain(Assert.IsType<ParagraphBlock>(blocks[0]).Content));
        Assert.Equal("After", Plain(Assert.IsType<ParagraphBlock>(blocks[1]).Content));
        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void ThreeMarkersMakeBoldItalicText()
    {
        var paragraph = Assert.IsType<ParagraphBlock>(MarkdownParser.Parse("This is ***very important*** news").Single());

        var run = paragraph.Content.Single(found => found.Text == "very important");
        Assert.Equal(InlineStyle.Bold | InlineStyle.Italic, run.Style);
    }

    [Fact]
    public void HostileInputsFinishQuickly()
    {
        var inputs = new[]
        {
            new string('[', 40_000),
            new string('*', 40_000),
            string.Concat(Enumerable.Repeat("[a](", 10_000)),
            string.Concat(Enumerable.Repeat("`", 40_000)),
            string.Concat(Enumerable.Repeat("_a ", 13_000)),
            string.Concat(Enumerable.Repeat("**a *b ", 5_000)),
        };

        var timer = System.Diagnostics.Stopwatch.StartNew();
        foreach (var input in inputs) MarkdownParser.Parse(input);

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(3), $"took {timer.Elapsed}");
    }

    [Fact]
    public void VeryDeepEmphasisAndHugeInputFinishWithoutFailing()
    {
        var deep = new string('*', 500) + "x" + new string('*', 500);
        var huge = string.Join('\n', Enumerable.Repeat("- **bold** `code` [link](https://github.com/a) text", 5000));

        Assert.NotNull(MarkdownParser.Parse(deep));
        Assert.True(MarkdownParser.Parse(huge).Count > 0);
    }
}
