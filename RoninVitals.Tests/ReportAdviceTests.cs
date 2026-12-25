using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class ReportAdviceTests
{
    /// <summary>A report's "What to do" comes from the advice text, so a check with a button and no text leaves its reader with nothing.</summary>
    [Fact]
    public void EveryCheckThatOffersAFixAlsoHasAdviceForTheReport()
    {
        var silent = VitalsCatalog.Sections
            .SelectMany(section => section.Symptoms)
            .SelectMany(symptom => symptom.Checks)
            .Where(check => check.RealCheck is not null && check.FixLabel is not null && string.IsNullOrWhiteSpace(check.FixInfoText))
            .Select(check => $"{check.Label} [{check.FixLabel}]")
            .Distinct()
            .ToList();

        Assert.True(silent.Count == 0, $"{silent.Count} with no advice: {string.Join("; ", silent)}");
    }
}
