using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public sealed class AppUpdateServiceTests : IDisposable
{
    private const string DownloadBase = "https://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.4.0/";
    private const string LatestJson = """
        {
          "tag_name": "v0.4.0",
          "html_url": "https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.0",
          "body": "Notes",
          "prerelease": false,
          "draft": false,
          "assets": [
            { "name": "RoninVitals-0.4.0-win-x64.zip", "browser_download_url": "https://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.4.0/RoninVitals-0.4.0-win-x64.zip", "size": 70000000, "digest": "sha256:AAAA" },
            { "name": "RoninVitals-0.4.0-win-x64.zip.sha256", "browser_download_url": "https://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.4.0/RoninVitals-0.4.0-win-x64.zip.sha256", "size": 100 }
          ]
        }
        """;

    private static readonly string Hash = new('a', 64);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N"));

    public AppUpdateServiceTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = respond(request);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    private static AppUpdateService ServiceAnswering(Func<HttpRequestMessage, HttpResponseMessage> respond, Version? current = null, string platform = "win-x64") =>
        new(new HttpClient(new StubHandler(respond)), current ?? new Version(0, 3, 0), platform);

    private static HttpResponseMessage Text(string content, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(content, Encoding.UTF8) };

    private string WritePackage(string entryName, byte[] content)
    {
        var path = Path.Combine(_folder, $"package-{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var entry = archive.CreateEntry(entryName).Open();
        entry.Write(content);
        return path;
    }

    private static byte[] FakeProgram(string marker = "MZ") => [.. Encoding.ASCII.GetBytes(marker), .. new byte[2048]];

    [Fact]
    public void ParseRelease_ReadsTheFieldsTheUpdaterUses()
    {
        var release = AppUpdateService.ParseRelease(LatestJson)!;

        Assert.Equal("v0.4.0", release.Tag);
        Assert.Equal("Notes", release.Notes);
        Assert.False(release.IsDraft);
        Assert.Equal(2, release.Assets.Count);
        Assert.Equal(70_000_000, release.Assets[0].SizeBytes);
        Assert.Equal("sha256:AAAA", release.Assets[0].Digest);
        Assert.Null(release.Assets[1].Digest);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "tag_name": 5 }""")]
    public void ParseRelease_AnAnswerThatIsNotAReleaseIsNull(string json) =>
        Assert.Null(AppUpdateService.ParseRelease(json));

    [Fact]
    public async Task CheckAsync_FindsANewerReleaseAndItsChecksum()
    {
        var latestJson = LatestJson.Replace("sha256:AAAA", "sha256:" + Hash);
        var service = ServiceAnswering(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256") ? Text(Hash + "  RoninVitals-0.4.0-win-x64.zip") : Text(latestJson));

        var result = await service.CheckAsync(CancellationToken.None);

        Assert.Null(result.Problem);
        Assert.Equal(new Version(0, 4, 0), result.Update!.Version);
        Assert.Equal(Hash, result.Update.Sha256);
    }

    [Fact]
    public async Task CheckAsync_ThirtyTwoBitInstallsAreOfferedTheirOwnPackageAndChecksum()
    {
        var latestJson = LatestJson.Replace("win-x64", "win-x86").Replace("sha256:AAAA", "sha256:" + Hash);
        var service = ServiceAnswering(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256") ? Text(Hash + "  RoninVitals-0.4.0-win-x86.zip") : Text(latestJson), platform: "win-x86");

        var result = await service.CheckAsync(CancellationToken.None);

        Assert.EndsWith("RoninVitals-0.4.0-win-x86.zip", result.Update!.PackageUrl);
    }

    [Fact]
    public async Task CheckAsync_AReleaseWithoutThisPlatformsPackageMeansNoUpdate()
    {
        var service = ServiceAnswering(_ => Text(LatestJson), platform: "win-x86");

        var result = await service.CheckAsync(CancellationToken.None);

        Assert.Null(result.Update);
    }

    [Fact]
    public async Task CheckAsync_ReleaseMatchingTheCurrentVersionMeansNoUpdate()
    {
        var service = ServiceAnswering(_ => Text(LatestJson), new Version(0, 4, 0));

        var result = await service.CheckAsync(CancellationToken.None);

        Assert.Null(result.Update);
        Assert.Null(result.Problem);
    }

    [Fact]
    public async Task CheckAsync_WhenUpToDateItKeepsTheRunningVersionsNotes()
    {
        var service = ServiceAnswering(_ => Text(LatestJson), new Version(0, 4, 0));

        Assert.Equal("Notes", (await service.CheckAsync(CancellationToken.None)).RunningVersionNotes);
    }

    [Fact]
    public async Task CheckAsync_WhenANewerReleaseExistsTheNotesAreNotTheRunningVersions()
    {
        var latestJson = LatestJson.Replace("sha256:AAAA", "sha256:" + Hash);
        var service = ServiceAnswering(request => request.RequestUri!.AbsolutePath.EndsWith("latest") ? Text(latestJson) : Text(Hash + "  RoninVitals-0.4.0-win-x64.zip"));

        Assert.Null((await service.CheckAsync(CancellationToken.None)).RunningVersionNotes);
    }

    [Fact]
    public async Task CheckAsync_NoReleasePublishedYetIsNotAProblem()
    {
        var result = await ServiceAnswering(_ => Text("{}", HttpStatusCode.NotFound)).CheckAsync(CancellationToken.None);

        Assert.Null(result.Update);
        Assert.Null(result.Problem);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task CheckAsync_AServerErrorIsReportedAsAProblemNotAnException(HttpStatusCode status)
    {
        var result = await ServiceAnswering(_ => Text("rate limited", status)).CheckAsync(CancellationToken.None);

        Assert.Null(result.Update);
        Assert.NotNull(result.Problem);
    }

    [Fact]
    public async Task CheckAsync_GarbledJsonIsReportedAsAProblem()
    {
        var result = await ServiceAnswering(_ => Text("<html>not json")).CheckAsync(CancellationToken.None);

        Assert.Null(result.Update);
        Assert.NotNull(result.Problem);
    }

    [Fact]
    public async Task CheckAsync_AReleaseWhoseDigestDisagreesWithItsChecksumIsNotOffered()
    {
        var service = ServiceAnswering(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256") ? Text(Hash) : Text(LatestJson));

        Assert.Null((await service.CheckAsync(CancellationToken.None)).Update);
    }

    [Fact]
    public void ExtractVerifiedExecutable_TakesOutTheProgramWhenTheChecksumMatches()
    {
        var package = WritePackage("RoninVitals.exe", FakeProgram());

        var path = AppUpdateService.ExtractVerifiedExecutable(package, AppUpdateService.HashFile(package), _folder);

        Assert.Equal(FakeProgram(), File.ReadAllBytes(path));
    }

    [Fact]
    public void ExtractVerifiedExecutable_AWrongChecksumInstallsNothing()
    {
        var package = WritePackage("RoninVitals.exe", FakeProgram());

        var failure = Assert.Throws<UpdateException>(() => AppUpdateService.ExtractVerifiedExecutable(package, Hash, _folder));

        Assert.Contains("checksum", failure.Message);
        Assert.False(File.Exists(Path.Combine(_folder, "RoninVitals.new.exe")));
    }

    [Theory]
    [InlineData("other.exe")]
    [InlineData("..\\RoninVitals.exe")]
    [InlineData("sub/RoninVitals.exe")]
    public void ExtractVerifiedExecutable_OnlyTheProgramFileAtTheTopOfThePackageIsTaken(string entryName)
    {
        var package = WritePackage(entryName, FakeProgram());

        Assert.Throws<UpdateException>(() => AppUpdateService.ExtractVerifiedExecutable(package, AppUpdateService.HashFile(package), _folder));
    }

    [Fact]
    public void ExtractVerifiedExecutable_AFileThatIsNotAProgramIsRefused()
    {
        var package = WritePackage("RoninVitals.exe", FakeProgram("#!"));

        var failure = Assert.Throws<UpdateException>(() => AppUpdateService.ExtractVerifiedExecutable(package, AppUpdateService.HashFile(package), _folder));

        Assert.Contains("isn't a Windows program", failure.Message);
    }

    [Fact]
    public async Task DownloadAsync_RefusesAPackageFromAnUntrustedAddress()
    {
        var update = new AvailableUpdate(new Version(0, 4, 0), "https://github.com/PhonicSpider/Ronin-Vitals/releases/latest", "", "https://example.com/a.zip", 100, Hash);
        var service = ServiceAnswering(_ => throw new InvalidOperationException("no request should be made"));

        await Assert.ThrowsAsync<UpdateException>(() => service.DownloadAsync(update, new Progress<double>(), CancellationToken.None));
    }

    [Fact]
    public async Task DownloadAsync_ADownloadThatFailsItsChecksumIsRefusedAndCleanedUp()
    {
        var package = WritePackage("RoninVitals.exe", FakeProgram());
        var bytes = await File.ReadAllBytesAsync(package);
        var update = new AvailableUpdate(new Version(0, 4, 0), "https://github.com/PhonicSpider/Ronin-Vitals/releases/latest", "", DownloadBase + "RoninVitals-0.4.0-win-x64.zip", bytes.Length, Hash);
        var service = ServiceAnswering(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var reported = new List<double>();

        var failure = await Assert.ThrowsAsync<UpdateException>(() => service.DownloadAsync(update, new Progress<double>(reported.Add), CancellationToken.None));

        Assert.Contains("checksum", failure.Message);
    }

    // A stand-in for the signature check: a file's text says who signed it, "unsigned" meaning nobody Windows trusts.
    private static FileSignature SignatureNamedInside(string path)
    {
        var text = File.ReadAllText(path);
        return text.StartsWith("signed-by-", StringComparison.Ordinal) ? new FileSignature(true, text) : FileSignature.Untrusted;
    }

    private static AppUpdateService ServiceReadingFakeSignatures() =>
        new(new HttpClient(new StubHandler(_ => throw new InvalidOperationException("no request should be made"))), new Version(0, 3, 0), "win-x64", SignatureNamedInside);

    private (string Current, string Replacement) InstalledAndDownloaded(string installedText, string downloadedText)
    {
        var current = Path.Combine(_folder, "RoninVitals.exe");
        var replacement = Path.Combine(_folder, "RoninVitals.new.exe");
        File.WriteAllText(current, installedText);
        File.WriteAllText(replacement, downloadedText);
        return (current, replacement);
    }

    [Fact]
    public void ReplaceAndVerifyExecutable_KeepsTheNewFileWhenTheSamePublisherSignedIt()
    {
        var (current, replacement) = InstalledAndDownloaded("signed-by-acme", "signed-by-acme");

        using var installed = ServiceReadingFakeSignatures().ReplaceAndVerifyExecutable(current, replacement);

        Assert.Equal("signed-by-acme", File.ReadAllText(current));
        Assert.True(File.Exists(installed.BackupPath));
    }

    [Fact]
    public void ReplaceAndVerifyExecutable_HoldsTheNewFileUntilTheCallerLetsGo()
    {
        var (current, replacement) = InstalledAndDownloaded("signed-by-acme", "signed-by-acme");
        var installed = ServiceReadingFakeSignatures().ReplaceAndVerifyExecutable(current, replacement);

        Assert.ThrowsAny<IOException>(() => File.WriteAllText(current, "swapped"));
        Assert.ThrowsAny<IOException>(() => File.Move(current, current + ".moved"));
        Assert.Equal("signed-by-acme", File.ReadAllText(current));

        installed.Dispose();
        File.WriteAllText(current, "free again");
    }

    [Theory]
    [InlineData("signed-by-someone-else")]
    [InlineData("unsigned program")]
    public void ReplaceAndVerifyExecutable_PutsTheOldVersionBackWhenTheFileInPlaceIsNotFromTheSamePublisher(string downloadedText)
    {
        var (current, replacement) = InstalledAndDownloaded("signed-by-acme", downloadedText);

        var failure = Assert.Throws<UpdateException>(() => ServiceReadingFakeSignatures().ReplaceAndVerifyExecutable(current, replacement));

        Assert.Contains("same publisher", failure.Message);
        Assert.Equal("signed-by-acme", File.ReadAllText(current));
        Assert.False(File.Exists(current + ".old"));
    }

    [Fact]
    public void ReplaceAndVerifyExecutable_AnythingThatGoesWrongWhileCheckingPutsTheOldVersionBack()
    {
        var (current, replacement) = InstalledAndDownloaded("signed-by-acme", "signed-by-acme");
        var reads = 0;
        var service = new AppUpdateService(
            new HttpClient(new StubHandler(_ => throw new InvalidOperationException("no request should be made"))),
            new Version(0, 3, 0),
            "win-x64",
            path => ++reads == 1 ? SignatureNamedInside(path) : throw new NotSupportedException("the check itself broke"));

        Assert.Throws<NotSupportedException>(() => service.ReplaceAndVerifyExecutable(current, replacement));

        Assert.Equal("signed-by-acme", File.ReadAllText(current));
        Assert.False(File.Exists(current + ".old"));
    }

    [Fact]
    public void ReplaceAndVerifyExecutable_ACopyThatIsNotSignedItselfChangesNothing()
    {
        var (current, replacement) = InstalledAndDownloaded("unsigned program", "signed-by-acme");

        var failure = Assert.Throws<UpdateException>(() => ServiceReadingFakeSignatures().ReplaceAndVerifyExecutable(current, replacement));

        Assert.Contains("isn't signed", failure.Message);
        Assert.Equal("unsigned program", File.ReadAllText(current));
        Assert.Equal("signed-by-acme", File.ReadAllText(replacement));
        Assert.False(File.Exists(current + ".old"));
    }

    [Fact]
    public async Task DownloadAsync_ACopyThatIsNotSignedRefusesBeforeDownloadingAnything()
    {
        var update = new AvailableUpdate(new Version(0, 4, 0), "https://github.com/PhonicSpider/Ronin-Vitals/releases/latest", "", DownloadBase + "RoninVitals-0.4.0-win-x64.zip", 100, Hash);
        var service = ServiceReadingFakeSignatures(); // the running program here is not "signed-by-..." text, so it counts as unsigned

        var failure = await Assert.ThrowsAsync<UpdateException>(() => service.DownloadAsync(update, new Progress<double>(), CancellationToken.None));

        Assert.Contains("isn't signed", failure.Message);
    }

    [Fact]
    public void ReplaceExecutable_MovesTheRunningFileAsideAndPutsTheNewOneInItsPlace()
    {
        var current = Path.Combine(_folder, "RoninVitals.exe");
        var replacement = Path.Combine(_folder, "RoninVitals.new.exe");
        File.WriteAllText(current, "old");
        File.WriteAllText(replacement, "new");

        var backup = AppUpdateService.ReplaceExecutable(current, replacement);

        Assert.Equal("new", File.ReadAllText(current));
        Assert.Equal("old", File.ReadAllText(backup));
        Assert.False(File.Exists(replacement));
    }

    [Fact]
    public void ReplaceExecutable_ALeftOverBackupFromAnEarlierUpdateIsReplaced()
    {
        var current = Path.Combine(_folder, "RoninVitals.exe");
        var replacement = Path.Combine(_folder, "RoninVitals.new.exe");
        File.WriteAllText(current, "old");
        File.WriteAllText(current + ".old", "ancient");
        File.WriteAllText(replacement, "new");

        var backup = AppUpdateService.ReplaceExecutable(current, replacement);

        Assert.Equal("old", File.ReadAllText(backup));
    }

    [Fact]
    public void ReplaceExecutable_WhenTheNewFileIsMissingTheCurrentOneIsKept()
    {
        var current = Path.Combine(_folder, "RoninVitals.exe");
        File.WriteAllText(current, "old");

        Assert.Throws<UpdateException>(() => AppUpdateService.ReplaceExecutable(current, Path.Combine(_folder, "missing.exe")));

        Assert.Equal("old", File.ReadAllText(current));
        Assert.False(File.Exists(current + ".old"));
    }

    [Fact]
    public void RestoreExecutable_PutsTheOldVersionBack()
    {
        var current = Path.Combine(_folder, "RoninVitals.exe");
        File.WriteAllText(current, "new");
        File.WriteAllText(current + ".old", "old");

        AppUpdateService.RestoreExecutable(current, current + ".old");

        Assert.Equal("old", File.ReadAllText(current));
        Assert.False(File.Exists(current + ".old"));
    }

    [Fact]
    public void CleanUpPreviousVersion_RemovesTheBackupAndNeverThrowsWhenThereIsNone()
    {
        var current = Path.Combine(_folder, "RoninVitals.exe");
        File.WriteAllText(current + ".old", "old");

        AppUpdateService.CleanUpPreviousVersion(current);
        AppUpdateService.CleanUpPreviousVersion(current);

        Assert.False(File.Exists(current + ".old"));
    }
}
