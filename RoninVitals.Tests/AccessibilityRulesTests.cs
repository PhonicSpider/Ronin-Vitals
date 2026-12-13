using System.Windows;
using System.Windows.Media;
using RoninVitals.Models;
using RoninVitals.Services;
using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

public class AccessibilityRulesTests
{
    [Fact]
    public void EveryStatusHasADistinctSpokenName()
    {
        var names = Enum.GetValues<CheckStatus>().Select(CheckStatusNames.For).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));
        Assert.Equal("Not checked", CheckStatusNames.For(CheckStatus.NotChecked));
    }

    [Fact]
    public void ATileReadsAsLabelAndValue()
    {
        var tile = new VitalMetricViewModel("CPU", "Vitals.Blue.Brush", () => new VitalSample(42, "42%"));

        Assert.Equal("CPU: 42%", tile.AccessibleName);
    }

    [Theory]
    [InlineData(1040, 860, 1092, 1040, 860)]   // fits as designed
    [InlineData(1040, 860, 900, 900, 860)]     // shrinks to the screen
    [InlineData(760, 620, 570, 570, 570)]      // the minimum cannot exceed the screen either
    public void AWindowIsFittedToTheUsableScreen(double desired, double minimum, double available, double expectedLength, double expectedMinimum)
    {
        var fitted = WindowFit.Fit(desired, minimum, available);

        Assert.Equal(expectedLength, fitted.Length);
        Assert.Equal(expectedMinimum, fitted.Minimum);
    }

    // ── Colours: the design tokens must keep readable text ──────────────────

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static double Contrast(string textColor, string backgroundColor) => UiThread.Run(() =>
    {
        var (lighter, darker) = (Luminance((Color)Application.Current.Resources[textColor]), Luminance((Color)Application.Current.Resources[backgroundColor]));
        if (lighter < darker) (lighter, darker) = (darker, lighter);
        return (lighter + 0.05) / (darker + 0.05);
    });

    private const double ReadableContrast = 4.5;

    [Theory]
    [InlineData("Vitals.OnAccent.Color", "Vitals.Teal.Color")]
    [InlineData("Vitals.OnAccent.Color", "Vitals.TealButtonEnd.Color")]
    [InlineData("Vitals.MutedDim.Color", "Vitals.Bg.Color")]
    [InlineData("Vitals.MutedDim.Color", "Vitals.Surface.Color")]
    [InlineData("Vitals.MutedDim.Color", "Vitals.Surface2.Color")]
    [InlineData("Vitals.MutedDim.Color", "Vitals.Surface3.Color")]
    [InlineData("Vitals.Muted.Color", "Vitals.Surface3.Color")]
    [InlineData("Vitals.Text.Color", "Vitals.Surface3.Color")]
    public void TextKeepsReadableContrastOnItsBackground(string textColor, string backgroundColor) =>
        Assert.True(Contrast(textColor, backgroundColor) >= ReadableContrast, $"{textColor} on {backgroundColor}");
}
