using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace RoninVitals.Services;

/// <summary>One file attached to a GitHub release. The digest is GitHub's own SHA-256 of the file ("sha256:..."), when it gives one.</summary>
public sealed record ReleaseAsset(string Name, string DownloadUrl, long SizeBytes, string? Digest);

/// <summary>The parts of a GitHub release the updater reads.</summary>
public sealed record ReleaseInfo(string Tag, string PageUrl, string Notes, bool IsPrerelease, bool IsDraft, IReadOnlyList<ReleaseAsset> Assets);

/// <summary>A newer Ronin Vitals the updater can download, with the checksum its package must match.</summary>
public sealed record AvailableUpdate(Version Version, string PageUrl, string Notes, string PackageUrl, long PackageSizeBytes, string Sha256)
{
    /// <summary>The package is the installer, to be run, rather than a zip holding the program.</summary>
    public bool IsSetup { get; init; }

    /// <summary>A single-file copy being offered the move to the installed layout.</summary>
    public bool IsMove { get; init; }
}

/// <summary>
/// Decides whether a GitHub release is a safe, newer version of Ronin Vitals. Only files from this project's own release downloads are
/// trusted, and a package is used only with a SHA-256 to check it against. Pure, so it can be tested with sample releases.
/// </summary>
public static partial class AppUpdateRules
{
    public const string Repository = "PhonicSpider/Ronin-Vitals";
    public const string LatestReleaseUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private const string ReleaseByTagUrlPrefix = "https://api.github.com/repos/" + Repository + "/releases/tags/";
    public const string ExecutableName = "RoninVitals.exe";

    /// <summary>The self-contained app is about 70 MB packed; anything far beyond this is not a Ronin Vitals release.</summary>
    public const long MaxPackageBytes = 400L * 1024 * 1024;

    private const string ReleaseDownloadPrefix = "https://github.com/" + Repository + "/releases/download/";
    private const string ReleasePagePrefix = "https://github.com/" + Repository + "/releases/";
    private const string DigestPrefix = "sha256:";

    /// <summary>Reads "v0.4.0", "0.4" or "v1.2.3-beta" as a version, or null when the text isn't a version.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var core = text.Trim().TrimStart('v', 'V');
        var suffixStart = core.IndexOfAny(['-', '+']);
        if (suffixStart >= 0) core = core[..suffixStart];

        return VersionPattern().IsMatch(core) && Version.TryParse(core, out var version) ? Normalize(version) : null;
    }

    /// <summary>Always major.minor.build, so 0.3 and 0.3.0 and 0.3.0.0 compare as the same version.</summary>
    public static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    public static string TagFor(Version version) => $"v{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";

    /// <summary>GitHub's answer for one release, by its tag.</summary>
    public static string ReleaseByTagUrl(Version version) => ReleaseByTagUrlPrefix + TagFor(version);

    /// <summary>The release's page on GitHub, which shows the same notes.</summary>
    public static string ReleasePageFor(Version version) => ReleasePagePrefix + "tag/" + TagFor(version);

    public const string SkipUpdateCheckArgument = "--skip-update-check";
    public const string SkipUpdateCheckVariable = "RONINVITALS_SKIP_UPDATE_CHECK";

    /// <summary>
    /// Whether the start-up update check is turned off: by the command-line flag, or by the environment variable set to 1 or true,
    /// which can be pushed to many PCs at once (for example from a remote-management tool).
    /// </summary>
    public static bool IsUpdateCheckDisabled(IEnumerable<string> arguments, string? variableValue) =>
        arguments.Contains(SkipUpdateCheckArgument, StringComparer.OrdinalIgnoreCase)
        || variableValue?.Trim() is "1" || string.Equals(variableValue?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The release platform name for a process architecture, or null when no package is published for it.</summary>
    public static string? PlatformFor(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "win-x64",
        Architecture.X86 => "win-x86",
        _ => null,
    };

    public static string PackageName(Version version, string platform) =>
        $"RoninVitals-{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}-{platform}.zip";

    /// <summary>A different name from the package above, so copies that only know how to swap one file never download it.</summary>
    public static string SetupName(Version version, string platform) =>
        $"RoninVitals-{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}-{platform}-setup.exe";

    public static string ChecksumName(Version version, string platform) => PackageName(version, platform) + ".sha256";

    /// <summary>Whether a download address is a file attached to one of this project's own GitHub releases, over HTTPS.</summary>
    public static bool IsTrustedDownloadUrl(string? url) =>
        url is not null && url.StartsWith(ReleaseDownloadPrefix, StringComparison.Ordinal) && !url.Contains("..", StringComparison.Ordinal);

    /// <summary>Whether a web page address is one of this project's own GitHub release pages, safe to open in the browser.</summary>
    public static bool IsTrustedPageUrl(string? url) =>
        url is not null && url.StartsWith(ReleasePagePrefix, StringComparison.Ordinal) && !url.Contains("..", StringComparison.Ordinal);

    /// <summary>
    /// Reads the SHA-256 for a package from a checksum file: "hash  name", "hash *name", "SHA256 (name) = hash" or just the hash.
    /// A line that names a different file is ignored. Returns the hash in lower case, or null when there isn't one.
    /// </summary>
    public static string? ParseSha256(string? checksumText, string packageName)
    {
        if (string.IsNullOrWhiteSpace(checksumText)) return null;

        foreach (var line in checksumText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var hash = Sha256Pattern().Match(line);
            if (!hash.Success) continue;

            var namesAnotherFile = (line.Contains(".zip", StringComparison.OrdinalIgnoreCase) || line.Contains(".exe", StringComparison.OrdinalIgnoreCase))
                && !line.Contains(packageName, StringComparison.OrdinalIgnoreCase);
            if (!namesAnotherFile) return hash.Value.ToLowerInvariant();
        }

        return null;
    }

    public static ReleaseAsset? FindAsset(ReleaseInfo release, string name) =>
        release.Assets.FirstOrDefault(asset => asset.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The update to offer, or null when there is none: the release must be a published, newer version with a package from this
    /// project's releases and a checksum, and GitHub's own digest of the package (when it gives one) must agree with that checksum.
    /// </summary>
    public static AvailableUpdate? FindUpdate(ReleaseInfo release, Version current, string? checksumText, string platform) =>
        ParseVersion(release.Tag) is { } version && IsNewer(version, current)
            ? Offer(release, version, PackageName(version, platform), checksumText)
            : null;

    /// <summary>The release's setup, under the same conditions. A move may be to the version already running, but never an older one.</summary>
    public static AvailableUpdate? FindSetup(ReleaseInfo release, Version current, string? checksumText, string platform, bool move) =>
        ParseVersion(release.Tag) is { } version && (IsNewer(version, current) || (move && version == Normalize(current)))
            && Offer(release, version, SetupName(version, platform), checksumText) is { } offer
            ? offer with { IsSetup = true, IsMove = move }
            : null;

    private static AvailableUpdate? Offer(ReleaseInfo release, Version version, string packageName, string? checksumText)
    {
        if (release.IsDraft || release.IsPrerelease) return null;

        var package = FindAsset(release, packageName);
        if (package is null || !IsTrustedDownloadUrl(package.DownloadUrl) || package.SizeBytes <= 0 || package.SizeBytes > MaxPackageBytes) return null;

        var checksum = ParseSha256(checksumText, package.Name);
        if (checksum is null) return null;

        if (package.Digest is { Length: > 0 } digest && !DigestAgrees(digest, checksum)) return null;

        var pageUrl = IsTrustedPageUrl(release.PageUrl) ? release.PageUrl : ReleasePagePrefix + "latest";
        return new AvailableUpdate(version, pageUrl, release.Notes, package.DownloadUrl, package.SizeBytes, checksum);
    }

    /// <summary>The notes of a published release, when it is the version that is running; otherwise null.</summary>
    public static string? NotesForRunningVersion(ReleaseInfo release, Version current) =>
        !release.IsDraft && !release.IsPrerelease && ParseVersion(release.Tag) is { } version && Normalize(version) == Normalize(current)
            ? release.Notes
            : null;

    /// <summary>The first lines of the release notes, cut to a length that fits the loading screen.</summary>
    public static string SummarizeNotes(string? notes, int maxLength = 400)
    {
        if (string.IsNullOrWhiteSpace(notes)) return string.Empty;

        var flattened = MarkdownMarksPattern().Replace(notes.Replace("\r", string.Empty), string.Empty);
        var lines = flattened.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var summary = string.Join(Environment.NewLine, lines);
        return summary.Length <= maxLength ? summary : summary[..maxLength].TrimEnd() + "...";
    }

    public static string DescribeSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):0} MB" : $"{Math.Max(bytes / 1024, 1)} KB";

    private static bool DigestAgrees(string digest, string checksum) =>
        digest.StartsWith(DigestPrefix, StringComparison.OrdinalIgnoreCase)
        && digest[DigestPrefix.Length..].Equals(checksum, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^\d+(\.\d+){1,3}$")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex(@"[#*`>]+")]
    private static partial Regex MarkdownMarksPattern();
}
