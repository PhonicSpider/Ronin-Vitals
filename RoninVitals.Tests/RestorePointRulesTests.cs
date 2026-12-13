using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class RestorePointRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CallStarted = Now.AddSeconds(-2);
    private const string Description = "Ronin Vitals debloat";

    private static RestorePointRecord Point(string description, DateTime createdUtc) => new(description, createdUtc);

    private static RestorePointOutcome Classify(IReadOnlyList<RestorePointRecord> points, TimeSpan? minimumGap = null) =>
        RestorePointRules.Classify(points, Description, CallStarted, Now, minimumGap ?? RestorePointRules.DefaultMinimumGap);

    [Fact]
    public void APointWithOurNameMadeSinceTheCallBeganWasCreated() =>
        Assert.Equal(RestorePointOutcome.Created, Classify([Point(Description, Now.AddSeconds(-1))]));

    [Fact]
    public void TheNameIsMatchedIgnoringCase() =>
        Assert.Equal(RestorePointOutcome.Created, Classify([Point("RONIN VITALS DEBLOAT", Now.AddSeconds(-1))]));

    [Fact]
    public void APointStampedAFewSecondsBeforeTheCallStillCounts() =>
        Assert.Equal(RestorePointOutcome.Created, Classify([Point(Description, CallStarted.AddSeconds(-20))]));

    [Fact]
    public void AnEarlierPointWithTheSameNameIsNotProofOfANewOne()
    {
        var yesterday = Point(Description, Now.AddDays(-3));

        Assert.Equal(RestorePointOutcome.Failed, Classify([yesterday]));
    }

    [Fact]
    public void WhenWindowsMadeADifferentPointRecentlyItSkippedOurs()
    {
        var recent = Point("Windows Update", Now.AddHours(-3));

        Assert.Equal(RestorePointOutcome.Throttled, Classify([recent]));
    }

    [Fact]
    public void WithNoPointAtAllTheAnswerIsFailed() =>
        Assert.Equal(RestorePointOutcome.Failed, Classify([]));

    [Fact]
    public void WithNoLimitOnHowOftenASkippedPointIsAFailureNotAThrottle()
    {
        var recent = Point("Windows Update", Now.AddHours(-3));

        Assert.Equal(RestorePointOutcome.Failed, Classify([recent], TimeSpan.Zero));
    }

    [Fact]
    public void ARecentPointOutsideACustomShorterLimitIsNotAThrottle()
    {
        var threeHoursAgo = Point("Windows Update", Now.AddHours(-3));

        Assert.Equal(RestorePointOutcome.Failed, Classify([threeHoursAgo], TimeSpan.FromHours(1)));
    }

    [Fact]
    public void ThrottledAndCreatedBothCountAsCovered()
    {
        Assert.True(new RestorePointResult(RestorePointOutcome.Created, "").Succeeded);
        Assert.True(new RestorePointResult(RestorePointOutcome.Throttled, "").Succeeded);
        Assert.False(new RestorePointResult(RestorePointOutcome.Failed, "").Succeeded);
        Assert.False(new RestorePointResult(RestorePointOutcome.SystemRestoreDisabled, "").Succeeded);
        Assert.False(new RestorePointResult(RestorePointOutcome.ElevationDeclined, "").Succeeded);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(60, 60)]
    [InlineData(1440, 1440)]
    public void TheGapComesFromTheRegistryMinutes(int minutes, int expectedMinutes) =>
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), RestorePointRules.MinimumGapFrom(minutes));

    [Theory]
    [InlineData(null)]
    [InlineData(-5)]
    [InlineData("soon")]
    public void ASettingThatIsMissingOrNonsenseMeansTheOneDayDefault(object? value) =>
        Assert.Equal(RestorePointRules.DefaultMinimumGap, RestorePointRules.MinimumGapFrom(value));

    // ── The notice shown before a change is approved ──────────────────────────

    private static readonly DateTime Noon = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    private static string? Notice(DateTime madeUtc, TimeSpan? gap = null, DateTime? nowUtc = null) =>
        RestorePointRules.EarlierPointNotice([Point("Windows Update", madeUtc)], nowUtc ?? Noon, gap ?? RestorePointRules.DefaultMinimumGap, TimeZoneInfo.Utc);

    [Fact]
    public void ARecentPointGivesANoticeSayingHowOldItIsAndWhenTheNextCanBeMade()
    {
        var notice = Notice(Noon.AddHours(-3));

        Assert.NotNull(notice);
        Assert.Contains("about 3 hours ago", notice);
        Assert.Contains("9:00 AM today", notice);
        Assert.Contains("after 9:00 AM tomorrow", notice);
        Assert.Contains("one new restore point every day", notice);
        Assert.Contains("relies on that earlier point", notice);
        Assert.Contains("never your own files", notice);
    }

    [Fact]
    public void AMinutesOldPointIsSaidInMinutes() =>
        Assert.Contains("20 minutes ago", Notice(Noon.AddMinutes(-20)));

    [Fact]
    public void APointFromLateYesterdayIsSaidToBeFromYesterdayAndTheNextOneIsToday()
    {
        var notice = Notice(Noon.AddHours(-20));

        Assert.Contains("4:00 PM yesterday", notice);
        Assert.Contains("after 4:00 PM today", notice);
    }

    [Fact]
    public void AnOldEnoughPointGivesNoNoticeBecauseANewOneCanBeMade() =>
        Assert.Null(Notice(Noon.AddHours(-25)));

    [Fact]
    public void WithNoPointsThereIsNothingToSay() =>
        Assert.Null(RestorePointRules.EarlierPointNotice([], Noon, RestorePointRules.DefaultMinimumGap, TimeZoneInfo.Utc));

    [Fact]
    public void WithNoLimitOnHowOftenThereIsNothingToSay() =>
        Assert.Null(Notice(Noon.AddMinutes(-5), TimeSpan.Zero));

    [Fact]
    public void ACustomGapIsNamedInPlainTerms() =>
        Assert.Contains("one new restore point every 6 hours", Notice(Noon.AddHours(-1), TimeSpan.FromHours(6)));

    [Fact]
    public void TheNewestPointDecidesNotAnOlderOne()
    {
        var points = new[] { Point("Old", Noon.AddHours(-30)), Point("Recent", Noon.AddHours(-2)) };

        Assert.Contains("about 2 hours ago", RestorePointRules.EarlierPointNotice(points, Noon, RestorePointRules.DefaultMinimumGap, TimeZoneInfo.Utc));
    }

    [Fact]
    public void ReadingTheRealListGivesPointsDatedInThePastInUtc()
    {
        if (!ElevationService.IsElevated) return; // Windows only lists restore points to administrators

        var points = RestorePointService.ReadRestorePoints();

        Assert.All(points, point =>
        {
            Assert.Equal(DateTimeKind.Utc, point.CreatedUtc.Kind);
            Assert.True(point.CreatedUtc < DateTime.UtcNow.AddMinutes(1));
        });
    }
}
