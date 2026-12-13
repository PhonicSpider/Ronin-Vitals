using System.Globalization;
using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class OutputLanguageTests
{
    private const string Command = "sfc /verifyonly";

    [Theory]
    [InlineData("en-US")]
    [InlineData("en-GB")]
    [InlineData("en-AU")]
    public void EnglishWindowsRunsTheCheckAsNormal(string cultureName) =>
        Assert.Null(OutputLanguage.NotReadableIn(new CultureInfo(cultureName), Command));

    [Theory]
    [InlineData("de-DE", "German")]
    [InlineData("fr-FR", "French")]
    [InlineData("ja-JP", "Japanese")]
    [InlineData("es-ES", "Spanish")]
    public void WindowsInAnotherLanguageIsNotCheckedAndSaysWhy(string cultureName, string languageName)
    {
        var result = OutputLanguage.NotReadableIn(new CultureInfo(cultureName), Command);

        Assert.NotNull(result);
        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains(languageName, result.ResultText);
        Assert.Contains("only read in English", result.ResultText);
        Assert.Equal(Command, result.TechCommand);
        Assert.Contains(cultureName, result.TechDetail);
    }

    [Fact]
    public void ThisPcsOwnLanguageIsUsedByTheCheckThemselves()
    {
        var expected = OutputLanguage.NotReadableIn(CultureInfo.CurrentUICulture, Command);

        Assert.Equal(expected, OutputLanguage.NotReadableHere(Command));
    }
}
