using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace RoninVitals.Services;

/// <summary>
/// The outcome of asking GitHub for a newer version. Update is null when there is none; Problem says why the check couldn't finish.
/// RunningVersionNotes is the release text of the version that is running, when GitHub's answer happened to be that release.
/// </summary>
public sealed record UpdateCheckResult(AvailableUpdate? Update, string? Problem, string? RunningVersionNotes = null);

/// <summary>An update step that failed. The message is written for the person using the app.</summary>
public sealed class UpdateException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>What the start-up flow needs from an updater, so the flow can be tested without a network or a window.</summary>
public interface IAppUpdater
{
    Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken);

    /// <summary>Downloads and checks the package, and returns the path of the new, verified program file.</summary>
    Task<string> DownloadAsync(AvailableUpdate update, IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>Puts the new program file in place of the running one and starts it. Throws UpdateException, with nothing changed, when it can't.</summary>
    void InstallAndStartNewVersion(string newExecutablePath);
}

/// <summary>
/// Looks for a newer Ronin Vitals on this project's GitHub releases and installs it with the person's go-ahead. A package is used only
/// when its SHA-256 matches the checksum published with the release and only the program file is taken out of it. That file must also
/// carry a signature Windows trusts from the same publisher as the running copy, checked before the swap and again once it is in place.
/// </summary>
public sealed class AppUpdateService(HttpClient http, Version currentVersion, string platform, Func<string, FileSignature>? readSignature = null) : IAppUpdater
{
    /// <summary>Set for an installed copy (which updates by running setup) and for a single-file copy (which may move to one).</summary>
    internal SetupTarget? Setup { get; init; }

    private readonly Func<string, FileSignature> _readSignature = readSignature ?? FileSignatures.Read;

    private const long MaxExecutableBytes = 500L * 1024 * 1024;
    private const long MaxChecksumBytes = 4096;
    private const long MaxReleaseAnswerBytes = 1024 * 1024;
    private const int CopyBufferBytes = 81920;
    private const string BackupSuffix = ".old";
    private const string NewFileName = "RoninVitals.new.exe";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(6);

    /// <summary>The version of the running app, as major.minor.build.</summary>
    public static Version CurrentVersion { get; } = AppUpdateRules.Normalize(typeof(AppUpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0));

    /// <summary>
    /// Only the published single-file app can replace itself. A build run from Visual Studio or `dotnet run` is a loose set of files,
    /// where swapping in the single-file program would leave a mix of old and new.
    /// </summary>
    public static bool CanUpdateInPlace => ReleaseBuild.IsSingleFile && Environment.ProcessPath is not null;

    /// <summary>The folder a copy was installed or unzipped into, when it has the launcher-and-app layout; otherwise null.</summary>
    public static string? InstalledRoot { get; } = Path.GetDirectoryName(Environment.ProcessPath) is { } folder && AppLayout.Root(folder) is { } root && root != folder ? root : null;

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CheckTimeout);

        try
        {
            using var response = await SendAsync(AppUpdateRules.LatestReleaseUrl, HttpCompletionOption.ResponseContentRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound) return new UpdateCheckResult(null, null); // no release published yet

            response.EnsureSuccessStatusCode();
            var release = ParseRelease(await response.Content.ReadAsStringAsync(timeout.Token));
            if (release is null || AppUpdateRules.ParseVersion(release.Tag) is not { } latest) return new UpdateCheckResult(null, null);
            var isNewer = AppUpdateRules.IsNewer(latest, currentVersion);
            var notes = isNewer ? null : AppUpdateRules.NotesForRunningVersion(release, currentVersion);
            var installed = Setup?.ExistingRoot is not null;

            if (isNewer && !installed)
                return new UpdateCheckResult(AppUpdateRules.FindUpdate(release, currentVersion, await Checksum(AppUpdateRules.PackageName(latest, platform)), platform), null);
            if (Setup is null) return new UpdateCheckResult(null, null, notes);

            var setup = AppUpdateRules.FindSetup(release, currentVersion, await Checksum(AppUpdateRules.SetupName(latest, platform)), platform, move: !installed);
            return new UpdateCheckResult(setup, null, notes);

            Task<string?> Checksum(string packageName) => ReadChecksumAsync(release, packageName, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(null, "GitHub didn't answer in time.");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException)
        {
            return new UpdateCheckResult(null, exception.Message);
        }
    }

    /// <summary>
    /// The setup for exactly <paramref name="version"/>, to repair a copy of it. Null when that release has none. Throws on a
    /// network failure, so being offline is not mistaken for a missing release.
    /// </summary>
    public async Task<AvailableUpdate?> FindRepairAsync(Version version, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CheckTimeout);

        using var response = await SendAsync(AppUpdateRules.ReleaseByTagUrl(version), HttpCompletionOption.ResponseContentRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;

        response.EnsureSuccessStatusCode();
        if (ParseRelease(await response.Content.ReadAsStringAsync(timeout.Token)) is not { } release) return null;

        var checksum = await ReadChecksumAsync(release, AppUpdateRules.SetupName(version, platform), timeout.Token);
        return AppUpdateRules.FindSetup(release, version, checksum, platform, move: true) is { } offer && offer.Version == AppUpdateRules.Normalize(version)
            ? offer
            : null;
    }

    /// <summary>
    /// The notes GitHub shows for one release, or null when GitHub says that release isn't there (or isn't published). Throws on a
    /// network failure or any other error answer, so a rate limit or an outage is not mistaken for "no notes".
    /// </summary>
    public async Task<string?> FetchReleaseNotesAsync(Version version, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CheckTimeout);

        using var response = await SendAsync(AppUpdateRules.ReleaseByTagUrl(version), HttpCompletionOption.ResponseContentRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;

        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxReleaseAnswerBytes) return null;

        var release = ParseRelease(await response.Content.ReadAsStringAsync(timeout.Token));
        return release is { IsDraft: false } && AppUpdateRules.ParseVersion(release.Tag) == AppUpdateRules.Normalize(version) ? release.Notes : null;
    }

    /// <summary>Reads the fields of GitHub's "latest release" answer the updater uses, or null when the answer isn't a release.</summary>
    public static ReleaseInfo? ParseRelease(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) return null;

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var assetList) && assetList.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetList.EnumerateArray())
            {
                var name = ReadString(asset, "name");
                var url = ReadString(asset, "browser_download_url");
                if (name is null || url is null) continue;

                var size = asset.TryGetProperty("size", out var sizeValue) && sizeValue.TryGetInt64(out var bytes) ? bytes : 0;
                assets.Add(new ReleaseAsset(name, url, size, ReadString(asset, "digest")));
            }
        }

        return new ReleaseInfo(tag.GetString()!, ReadString(root, "html_url") ?? string.Empty, ReadString(root, "body") ?? string.Empty,
            ReadBool(root, "prerelease"), ReadBool(root, "draft"), assets);
    }

    public async Task<string> DownloadAsync(AvailableUpdate update, IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (!AppUpdateRules.IsTrustedDownloadUrl(update.PackageUrl))
            throw new UpdateException("The update isn't from Ronin Vitals' own releases, so it was not downloaded.");

        // A copy that can't vouch for the publisher would refuse the update at the end, so say so before downloading it.
        var running = _readSignature(Environment.ProcessPath!);
        RequireSignedRunningCopy(running);

        var folder = Path.Combine(Path.GetTempPath(), "RoninVitals-update", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var packagePath = Path.Combine(folder, update.IsSetup
                ? AppUpdateRules.SetupName(update.Version, platform)
                : AppUpdateRules.PackageName(update.Version, platform));
            await DownloadPackageAsync(update, packagePath, progress, cancellationToken);

            var executablePath = update.IsSetup
                ? VerifiedSetup(packagePath, update.Sha256)
                : ExtractVerifiedExecutable(packagePath, update.Sha256, folder);
            EnsureVersionMatches(executablePath, update.Version);
            RequireSamePublisher(running, _readSignature(executablePath));
            if (!update.IsSetup) File.Delete(packagePath);
            return executablePath;
        }
        catch
        {
            TryDeleteFolder(folder);
            throw;
        }
    }

    private const string ChecksumMismatch = "The download didn't match its checksum, so it was not installed. Try again, or download Ronin Vitals from its GitHub page.";

    private static string VerifiedSetup(string setupPath, string expectedSha256)
    {
        if (!HashFile(setupPath).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase)) throw new UpdateException(ChecksumMismatch);
        if (!StartsWithExecutableMarker(setupPath)) throw new UpdateException("The download isn't a Windows program, so it was not installed.");
        return setupPath;
    }

    /// <summary>
    /// Setup can't replace files that are in use, and only something still running can tell whether it worked. So a copy of the
    /// program is started from the temp folder to run setup, and this one closes.
    /// </summary>
    private void HandOverToUpdater(string setupPath, SetupTarget target)
    {
        RequireSamePublisher(_readSignature(Environment.ProcessPath!), _readSignature(setupPath));
        try
        {
            var plan = PlanFor(setupPath, target, Environment.ProcessPath!, Environment.ProcessId, UpdateLog.Path);
            // An installed copy sends its small launcher; a single-file copy is all there is to send.
            var updater = target.ExistingRoot is { } root ? Path.Combine(root, AppLayout.LauncherName) : Environment.ProcessPath!;
            FinishMachine.StartCopy(updater, plan.ToArguments());
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            throw new UpdateException("The installer couldn't be started, so nothing was changed.", exception);
        }
    }

    internal static FinishPlan PlanFor(string setupPath, SetupTarget target, string runningProgram, int processId, string logPath)
    {
        var root = target.ExistingRoot;
        return new FinishPlan(
            setupPath,
            SetupRules.Arguments(target),
            processId,
            Reopen: root is null ? runningProgram : Path.Combine(root, AppLayout.LauncherName),
            logPath,
            TargetRoot: root is null ? null : SetupRules.TargetRoot(root),
            OldProgram: root is null ? runningProgram : null,
            OldRoot: root is not null && SetupRules.IsDriveRoot(root) ? root : null);
    }

    /// <summary>Checks the package against its checksum, then takes out the program file and nothing else.</summary>
    public static string ExtractVerifiedExecutable(string packagePath, string expectedSha256, string destinationFolder)
    {
        if (!HashFile(packagePath).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException(ChecksumMismatch);

        using var package = ZipFile.OpenRead(packagePath);
        var entry = package.Entries.FirstOrDefault(candidate => candidate.FullName.Equals(AppUpdateRules.ExecutableName, StringComparison.OrdinalIgnoreCase));
        if (entry is null || entry.Length == 0 || entry.Length > MaxExecutableBytes)
            throw new UpdateException("The download doesn't hold the Ronin Vitals program file, so it was not installed.");

        var executablePath = Path.Combine(destinationFolder, NewFileName);
        using (var source = entry.Open())
        using (var target = new FileStream(executablePath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            CopyUpTo(source, target, MaxExecutableBytes);
        }

        if (!StartsWithExecutableMarker(executablePath))
            throw new UpdateException("The download isn't a Windows program, so it was not installed.");

        return executablePath;
    }

    public void InstallAndStartNewVersion(string newExecutablePath)
    {
        if (Setup is { } target && newExecutablePath.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase))
        {
            HandOverToUpdater(newExecutablePath, target);
            return;
        }

        var currentPath = Environment.ProcessPath ?? throw new UpdateException("Ronin Vitals couldn't find where it is installed.");
        var installed = ReplaceAndVerifyExecutable(currentPath, newExecutablePath);
        try
        {
            // The verified file stays held until the new version is running, so it can't be swapped in between.
            Process.Start(new ProcessStartInfo(currentPath) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(currentPath)! })?.Dispose();
            installed.Dispose();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            installed.Dispose();
            PutPreviousVersionBack(currentPath, installed.BackupPath, installed.PreviousHash, removeCurrentIfRefused: false);
            throw new UpdateException("The new version couldn't be started, so the current version was kept.", exception);
        }
    }

    /// <summary>
    /// Swaps the new program in, then checks the file now sitting at the installed location while holding it. The copy in the temp
    /// folder could have been changed by another program after its first check, but this one is in the app's own folder. If anything
    /// goes wrong, the old version is put back.
    /// </summary>
    internal InstalledUpdate ReplaceAndVerifyExecutable(string currentPath, string newPath)
    {
        var known = _readSignature(currentPath);
        RequireSignedRunningCopy(known);
        var previousHash = HashRunningCopy(currentPath);
        var backupPath = ReplaceExecutable(currentPath, newPath);
        FileStream? held = null;
        try
        {
            held = FileGuard.TryHold(currentPath) ?? throw new UpdateException("The new version couldn't be checked after it was put in place, so the current version was kept.");
            RequireSamePublisher(known, _readSignature(currentPath));
            return new InstalledUpdate(backupPath, previousHash, held);
        }
        catch
        {
            held?.Dispose();
            PutPreviousVersionBack(currentPath, backupPath, previousHash, removeCurrentIfRefused: true);
            throw;
        }
    }

    private static string HashRunningCopy(string currentPath)
    {
        try
        {
            return HashFile(currentPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException("Ronin Vitals couldn't read its own program file, so nothing was changed.", exception);
        }
    }

    /// <summary>
    /// Moves the old program back, only if it is still the file that was moved aside: another program could have changed it since.
    /// It is held from the check to the move so it can't be rewritten in between.
    /// </summary>
    /// <param name="removeCurrentIfRefused">True when the file now in place failed its check, so it mustn't be left to run.</param>
    private static void PutPreviousVersionBack(string currentPath, string backupPath, string previousHash, bool removeCurrentIfRefused)
    {
        const string getAgain = " Download Ronin Vitals from GitHub again.";
        string problem;
        try
        {
            using var held = new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (Convert.ToHexString(SHA256.HashData(held)).Equals(previousHash, StringComparison.OrdinalIgnoreCase))
            {
                RestoreExecutable(currentPath, backupPath);
                return;
            }

            problem = "The saved copy of the previous version was changed by another program, so it was not put back.";
        }
        catch (FileNotFoundException)
        {
            problem = "The saved copy of the previous version is gone, so it couldn't be put back. Security software may have removed it.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = "The previous version couldn't be put back: another program is holding a file, or the folder can't be written to.";
        }

        if (removeCurrentIfRefused) TryDelete(currentPath);
        throw new UpdateException(problem + getAgain);
    }

    /// <summary>Refuses a program that isn't signed by the same publisher as the running copy, so a tampered release can't install itself.</summary>
    private static void RequireSamePublisher(FileSignature running, FileSignature candidate)
    {
        RequireSignedRunningCopy(running);
        if (!PublisherRules.IsSamePublisher(running, candidate))
            throw new UpdateException("The update isn't signed by the same publisher as this copy of Ronin Vitals, so it was not installed.");
    }

    private static void RequireSignedRunningCopy(FileSignature running)
    {
        if (!running.IsValid)
            throw new UpdateException("This copy of Ronin Vitals isn't signed, so it can't confirm who made the update. Download the new version from GitHub instead.");
    }

    /// <summary>
    /// Windows lets a running program be renamed but not overwritten, so the running file moves aside and the new one takes its name.
    /// Returns the path the old file was moved to. If the new file can't be put in place, the old one is put back.
    /// </summary>
    public static string ReplaceExecutable(string currentPath, string newPath)
    {
        var backupPath = currentPath + BackupSuffix;
        try
        {
            if (File.Exists(backupPath)) File.Delete(backupPath);
            File.Move(currentPath, backupPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException("Ronin Vitals couldn't make room for the new version. If it is in a protected folder, move it to your own folder or download the new version from GitHub.", exception);
        }

        try
        {
            File.Move(newPath, currentPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            RestoreExecutable(currentPath, backupPath);
            throw new UpdateException("Ronin Vitals couldn't put the new version in place, so the current version was kept.", exception);
        }

        return backupPath;
    }

    public static void RestoreExecutable(string currentPath, string backupPath)
    {
        if (File.Exists(currentPath)) File.Delete(currentPath);
        File.Move(backupPath, currentPath);
    }

    /// <summary>Removes the old program file an earlier update left beside this one. Best effort: a locked file is left for next time.</summary>
    public static void CleanUpPreviousVersion(string currentPath)
    {
        TryDelete(currentPath + BackupSuffix);
        TryDeleteFolder(Path.Combine(Path.GetTempPath(), "RoninVitals-update"));
        // Where an updater was copied to: ProgramData when the app was elevated, the temp folder when it was not.
        foreach (var place in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Path.GetTempPath() })
            foreach (var folder in Directory.EnumerateDirectories(place, FinishMachine.UpdaterFolderPrefix + "*"))
                TryDeleteFolder(folder);
    }

    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private async Task<string?> ReadChecksumAsync(ReleaseInfo release, string packageName, CancellationToken cancellationToken)
    {
        var asset = AppUpdateRules.FindAsset(release, packageName + ".sha256");
        if (asset is null || !AppUpdateRules.IsTrustedDownloadUrl(asset.DownloadUrl) || asset.SizeBytes > MaxChecksumBytes) return null;

        using var response = await SendAsync(asset.DownloadUrl, HttpCompletionOption.ResponseContentRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        return response.Content.Headers.ContentLength > MaxChecksumBytes ? null : await response.Content.ReadAsStringAsync(cancellationToken);
    }

    private async Task DownloadPackageAsync(AvailableUpdate update, string packagePath, IProgress<double> progress, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(update.PackageUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (!IsGitHubHost(response.RequestMessage?.RequestUri))
            throw new UpdateException("The update was sent from somewhere other than GitHub, so it was not downloaded.");

        var total = response.Content.Headers.ContentLength ?? update.PackageSizeBytes;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var target = new FileStream(packagePath, FileMode.Create, FileAccess.Write, FileShare.None);

        var buffer = new byte[CopyBufferBytes];
        long received = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            received += read;
            if (received > AppUpdateRules.MaxPackageBytes) throw new UpdateException("The download is far larger than expected, so it was stopped.");

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            if (total > 0) progress.Report(Math.Min((double)received / total, 1));
        }
    }

    private Task<HttpResponseMessage> SendAsync(string url, HttpCompletionOption completion, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("RoninVitals", $"{currentVersion.Major}.{currentVersion.Minor}.{currentVersion.Build}"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        return http.SendAsync(request, completion, cancellationToken);
    }

    private static bool IsGitHubHost(Uri? address) =>
        address is { Scheme: "https" } && (address.Host == "github.com" || address.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    private static void EnsureVersionMatches(string executablePath, Version expected)
    {
        var info = FileVersionInfo.GetVersionInfo(executablePath);
        var actual = AppUpdateRules.ParseVersion(info.ProductVersion) ?? AppUpdateRules.ParseVersion(info.FileVersion);
        if (actual != AppUpdateRules.Normalize(expected))
            throw new UpdateException("The download isn't the version it was meant to be, so it was not installed.");
    }

    private static bool StartsWithExecutableMarker(string path)
    {
        using var stream = File.OpenRead(path);
        return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
    }

    private static void CopyUpTo(Stream source, Stream target, long maxBytes)
    {
        var buffer = new byte[CopyBufferBytes];
        long copied = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            copied += read;
            if (copied > maxBytes) throw new UpdateException("The program file in the download is far larger than expected, so it was not installed.");

            target.Write(buffer, 0, read);
        }
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool ReadBool(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Trace.TraceInformation($"Couldn't remove {path}: {exception.Message}"); }
    }

    private static void TryDeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Trace.TraceInformation($"Couldn't remove {path}: {exception.Message}"); }
    }
}

/// <summary>The new program in its place, with the file held open until it has been started. Dispose to let go of it.</summary>
internal sealed class InstalledUpdate(string backupPath, string previousHash, FileStream held) : IDisposable
{
    /// <summary>Where the previous version was moved, to put back if starting the new one fails.</summary>
    public string BackupPath { get; } = backupPath;

    /// <summary>What the previous version hashed to before it moved, so only that file is put back.</summary>
    public string PreviousHash { get; } = previousHash;

    public void Dispose() => held.Dispose();
}
