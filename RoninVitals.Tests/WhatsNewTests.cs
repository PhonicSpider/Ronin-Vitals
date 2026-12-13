using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class WhatsNewRulesTests
{
    private static readonly Version Running = new(0, 4, 1);

    [Fact]
    public void ARunningVersionAlreadyShownIsNotShownAgain() => Assert.False(WhatsNewRules.ShouldShow(Running, new Version(0, 4, 1)));

    [Fact]
    public void ANewerVersionAlreadyShownMeansNothingAfterADowngrade() => Assert.False(WhatsNewRules.ShouldShow(Running, new Version(0, 5, 0)));

    [Fact]
    public void ANewerRunningVersionIsShown() => Assert.True(WhatsNewRules.ShouldShow(Running, new Version(0, 4, 0)));

    [Fact]
    public void AFirstRunWithNothingRememberedIsShown() => Assert.True(WhatsNewRules.ShouldShow(Running, null));

    [Fact]
    public void FourPartVersionsAreComparedAsThreeParts() => Assert.False(WhatsNewRules.ShouldShow(new Version(0, 4, 1, 7), new Version(0, 4, 1)));

    [Theory]
    [InlineData("https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.1", true)]
    [InlineData("https://github.com/PhonicSpider/Ronin-Vitals", true)]
    [InlineData("http://github.com/PhonicSpider/Ronin-Vitals", false)]
    [InlineData("https://evil.example/github.com", false)]
    [InlineData("https://github.com.evil.example/x", false)]
    [InlineData("https://user:pass@github.com/x", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("mailto:someone@example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyGitHubWebLinksOpenFromTheNotes(string? url, bool expected) => Assert.Equal(expected, WhatsNewRules.IsOpenableLink(url));

    [Fact]
    public void LongNotesAreCutAndMarked()
    {
        var trimmed = WhatsNewRules.TrimNotes(new string('a', WhatsNewRules.MaxNotesLength + 500));

        Assert.True(trimmed.Length < WhatsNewRules.MaxNotesLength + 10);
        Assert.EndsWith("\u2026", trimmed);
    }

    [Fact]
    public void ReleaseAddressesUseTheTagForm()
    {
        Assert.Equal("https://api.github.com/repos/PhonicSpider/Ronin-Vitals/releases/tags/v0.4.1", AppUpdateRules.ReleaseByTagUrl(new Version(0, 4, 1)));
        Assert.Equal("https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.1", AppUpdateRules.ReleasePageFor(new Version(0, 4, 1, 0)));
        Assert.True(AppUpdateRules.IsTrustedPageUrl(AppUpdateRules.ReleasePageFor(new Version(0, 4, 1))));
    }

    private static ReleaseInfo Release(string tag, bool draft = false, bool prerelease = false) =>
        new(tag, "https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/" + tag, "Notes for " + tag, prerelease, draft, []);

    [Fact]
    public void TheLatestReleaseGivesNotesWhenItIsTheRunningVersion() =>
        Assert.Equal("Notes for v0.4.1", AppUpdateRules.NotesForRunningVersion(Release("v0.4.1"), new Version(0, 4, 1)));

    [Fact]
    public void ANewerReleaseIsNotTheRunningVersionsNotes() =>
        Assert.Null(AppUpdateRules.NotesForRunningVersion(Release("v0.5.0"), new Version(0, 4, 1)));

    [Fact]
    public void AnOlderReleaseIsNotTheRunningVersionsNotes() =>
        Assert.Null(AppUpdateRules.NotesForRunningVersion(Release("v0.4.0"), new Version(0, 4, 1)));

    [Fact]
    public void ADraftOrPrereleaseGivesNoNotes()
    {
        Assert.Null(AppUpdateRules.NotesForRunningVersion(Release("v0.4.1", draft: true), new Version(0, 4, 1)));
        Assert.Null(AppUpdateRules.NotesForRunningVersion(Release("v0.4.1", prerelease: true), new Version(0, 4, 1)));
    }
}

public sealed class WhatsNewStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_folder, "nested", "whats-new.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void NothingSavedLoadsAsNull() => Assert.Null(new WhatsNewStore(FilePath).LastShown());

    [Fact]
    public void TheShownVersionSurvivesARestart()
    {
        Assert.True(new WhatsNewStore(FilePath).MarkShown(new Version(0, 4, 1)));

        Assert.Equal(new Version(0, 4, 1), new WhatsNewStore(FilePath).LastShown());
    }

    [Fact]
    public void MarkingAgainReplacesTheEarlierVersion()
    {
        var store = new WhatsNewStore(FilePath);
        store.MarkShown(new Version(0, 4, 0));
        store.MarkShown(new Version(0, 4, 1));

        Assert.Equal(new Version(0, 4, 1), store.LastShown());
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"LastShown\": 5}")]
    [InlineData("")]
    public void ADamagedFileLoadsAsNullInsteadOfFailing(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);

        Assert.Null(new WhatsNewStore(FilePath).LastShown());
    }

    [Fact]
    public void AFolderThatCantBeWrittenReportsFalseInsteadOfThrowing()
    {
        Directory.CreateDirectory(_folder);
        var blocker = Path.Combine(_folder, "blocker");
        File.WriteAllText(blocker, "a file where a folder is needed");

        Assert.False(new WhatsNewStore(Path.Combine(blocker, "whats-new.json")).MarkShown(new Version(0, 4, 1)));
    }
}

public sealed class WhatsNewFlowTests : IDisposable
{
    private static readonly Version Running = new(0, 4, 1);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N"));
    private WhatsNewStore Store => new(Path.Combine(_folder, "whats-new.json"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task NotesTheUpdateCheckAlreadyHasAreShownWithoutAskingTheNetwork()
    {
        var asked = false;
        var flow = new WhatsNewFlow(Store, (_, _) => { asked = true; return Task.FromResult<string?>("fetched"); });

        var content = await flow.PrepareAsync(Running, "From the update check", mayUseNetwork: true, CancellationToken.None);

        Assert.Equal("From the update check", content!.Notes);
        Assert.False(asked);
        Assert.Equal("https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.1", content.PageUrl);
    }

    [Fact]
    public async Task WithNoNotesInHandTheyAreFetched()
    {
        var flow = new WhatsNewFlow(Store, (version, _) => Task.FromResult<string?>($"Notes for {version}"));

        var content = await flow.PrepareAsync(Running, null, mayUseNetwork: true, CancellationToken.None);

        Assert.Equal("Notes for 0.4.1", content!.Notes);
    }

    [Fact]
    public async Task BlankNotesInHandAreFetchedInstead()
    {
        var flow = new WhatsNewFlow(Store, (_, _) => Task.FromResult<string?>("Fetched"));

        Assert.Equal("Fetched", (await flow.PrepareAsync(Running, "  ", true, CancellationToken.None))!.Notes);
    }

    [Fact]
    public async Task AFreshInstallSeesTheNotes()
    {
        var flow = new WhatsNewFlow(Store, (_, _) => Task.FromResult<string?>("Notes"));

        Assert.NotNull(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
    }

    [Fact]
    public async Task EachVersionIsShownOnlyOnce()
    {
        var flow = new WhatsNewFlow(Store, (_, _) => Task.FromResult<string?>("Notes"));

        Assert.NotNull(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
        Assert.Null(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
    }

    [Fact]
    public async Task ANewerVersionIsShownAfterAnEarlierOne()
    {
        var flow = new WhatsNewFlow(Store, (_, _) => Task.FromResult<string?>("Notes"));

        await flow.PrepareAsync(new Version(0, 4, 0), null, true, CancellationToken.None);

        Assert.NotNull(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
    }

    [Fact]
    public async Task WhenTheNetworkIsOffNothingShowsAndItIsTriedAgainNextStart()
    {
        var offline = true;
        var flow = new WhatsNewFlow(Store, (_, _) => offline ? throw new HttpRequestException("offline") : Task.FromResult<string?>("Notes"));

        Assert.Null(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
        Assert.Null(Store.LastShown());

        offline = false;
        Assert.Equal("Notes", (await flow.PrepareAsync(Running, null, true, CancellationToken.None))!.Notes);
    }

    [Fact]
    public async Task AGitHubErrorOrTimeoutIsTriedAgainNextStart()
    {
        var flow = new WhatsNewFlow(Store, (_, _) => throw new OperationCanceledException());

        Assert.Null(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
        Assert.Null(Store.LastShown());
    }

    [Fact]
    public async Task AReleaseWithNoNotesIsRememberedAndNotAskedAboutAgain()
    {
        var fetches = 0;
        var flow = new WhatsNewFlow(Store, (_, _) => { fetches++; return Task.FromResult<string?>(null); });

        Assert.Null(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
        Assert.Null(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
        Assert.Equal(1, fetches);
    }

    [Fact]
    public async Task TheNetworkIsNotUsedWhenTheUpdateCheckIsSwitchedOffAndTheVersionStaysUnseen()
    {
        var flow = new WhatsNewFlow(Store, (_, _) => throw new InvalidOperationException("must not fetch"));

        Assert.Null(await flow.PrepareAsync(Running, null, mayUseNetwork: false, CancellationToken.None));
        Assert.Null(Store.LastShown());
    }

    [Fact]
    public async Task ANoteThatIsBlankShowsNothing()
    {
        var flow = new WhatsNewFlow(Store, (_, _) => Task.FromResult<string?>("   "));

        Assert.Null(await flow.PrepareAsync(Running, null, true, CancellationToken.None));
    }

    [Fact]
    public async Task CancellingTheStartIsNotTreatedAsAFailure()
    {
        using var cancelled = new CancellationTokenSource();
        var flow = new WhatsNewFlow(Store, (_, _) => Task.FromCanceled<string?>(new CancellationToken(true)));

        Assert.Null(await flow.PrepareAsync(Running, null, true, cancelled.Token));
    }
}

public class FetchReleaseNotesTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string? RequestedUrl { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestedUrl = request.RequestUri!.ToString();
            var response = respond(request);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (AppUpdateService Service, StubHandler Handler) Build(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        return (new AppUpdateService(new HttpClient(handler), new Version(0, 4, 1), "win-x64"), handler);
    }

    [Fact]
    public async Task ReturnsTheNotesOfTheReleaseWithThatTag()
    {
        var (service, handler) = Build(_ => Json("""{ "tag_name": "v0.4.1", "body": "## Fixed\n- A thing", "draft": false, "assets": [] }"""));

        Assert.Equal("## Fixed\n- A thing", await service.FetchReleaseNotesAsync(new Version(0, 4, 1), CancellationToken.None));
        Assert.Equal("https://api.github.com/repos/PhonicSpider/Ronin-Vitals/releases/tags/v0.4.1", handler.RequestedUrl);
    }

    [Fact]
    public async Task ANotFoundReleaseGivesNull()
    {
        var (service, _) = Build(_ => Json("{}", HttpStatusCode.NotFound));

        Assert.Null(await service.FetchReleaseNotesAsync(new Version(0, 4, 1), CancellationToken.None));
    }

    [Fact]
    public async Task AnAnswerForADifferentVersionIsNotShown()
    {
        var (service, _) = Build(_ => Json("""{ "tag_name": "v0.3.0", "body": "Old notes", "assets": [] }"""));

        Assert.Null(await service.FetchReleaseNotesAsync(new Version(0, 4, 1), CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task AnErrorAnswerThrowsSoItIsNotMistakenForNoNotes(HttpStatusCode status)
    {
        var (service, _) = Build(_ => Json("{}", status));

        await Assert.ThrowsAsync<HttpRequestException>(() => service.FetchReleaseNotesAsync(new Version(0, 4, 1), CancellationToken.None));
    }

    [Fact]
    public async Task ADraftReleaseIsNotShown()
    {
        var (service, _) = Build(_ => Json("""{ "tag_name": "v0.4.1", "body": "Unfinished", "draft": true, "assets": [] }"""));

        Assert.Null(await service.FetchReleaseNotesAsync(new Version(0, 4, 1), CancellationToken.None));
    }
}
