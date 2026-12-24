using System.Management;
using System.Text.RegularExpressions;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

/// <summary>
/// Drive-fragmentation check, HDD only: SSDs and NVMe drives don't fragment in a way that matters, so
/// they are answered without touching any fragmentation API. For an HDD the WMI DefragAnalysis method
/// needs administrator rights (tested against a real drive); the app already holds them from launch, and
/// if it does not, the exe relaunches itself elevated for just this call.
/// </summary>
public static partial class DriveFragmentationService
{

    private const double FragmentedPercentThreshold = 10;

    // Exit codes shared by the in-process call and the elevated helper.
    private const int ExitNotFragmented = 0;
    private const int ExitFragmented = 1;
    private const int ExitUnknown = 2;

    [GeneratedRegex(@"^[A-Za-z]:$")]
    private static partial Regex DriveLetterPattern();

    public static CheckResult CheckFragmentation()
    {
        var inventory = EnvironmentInfoService.GatherDriveInventory();
        if (ExplainNothingToAnalyze(inventory) is { } explained) return explained;
        var hddLetters = GetHddDriveLetters(inventory);

        if (!ElevationService.IsElevated)
            return AdminAccess.Check(AdminJobs.Fragmentation,
                new CheckResult(CheckStatus.NotChecked, "Checking fragmentation needs administrator rights."));

        // One representative drive: analysing takes long enough without doing every one.
        var driveLetter = hddLetters[0];
        return MapExitCode(AnalyzeDrive(driveLetter), driveLetter);
    }

    private static CheckResult MapExitCode(int exitCode, string driveLetter) => exitCode switch
    {
        ExitNotFragmented => new CheckResult(CheckStatus.Pass, $"Drive {driveLetter} isn't significantly fragmented."),
        ExitFragmented => new CheckResult(CheckStatus.Warn, $"Drive {driveLetter} is fragmented enough that defragmenting could help performance."),
        _ => new CheckResult(CheckStatus.NotChecked, $"Couldn't determine fragmentation on drive {driveLetter}."),
    };

    /// <summary>Analyzes one drive ("C:") and returns an exit code (see MapExitCode). Needs administrator rights.</summary>
    internal static int AnalyzeDrive(string driveLetter)
    {
        // The value goes into a WMI query, so accept only a bare drive letter.
        if (!DriveLetterPattern().IsMatch(driveLetter)) return ExitUnknown;

        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Volume WHERE DriveLetter = '{driveLetter}'");
            using var volumes = searcher.Get();

            ManagementObject? volume = null;
            foreach (ManagementObject match in volumes) { volume = match; break; }
            if (volume is null) return ExitUnknown;

            using (volume)
            {
                using var analysis = volume.InvokeMethod("DefragAnalysis", null, null);
                if (analysis is null || Convert.ToUInt32(analysis["ReturnValue"]) != 0) return ExitUnknown;

                using var details = (ManagementBaseObject)analysis["DefragAnalysis"];
                var percentFragmented = details["TotalPercentFragmentation"];
                if (percentFragmented is null) return ExitUnknown;

                return Convert.ToDouble(percentFragmented) < FragmentedPercentThreshold ? ExitNotFragmented : ExitFragmented;
            }
        }
        catch (Exception)
        {
            return ExitUnknown; // WMI refused or failed; report "couldn't determine" rather than crash
        }
    }

    /// <summary>Drive letters that sit on a genuine HDD, from the shared drive inventory.</summary>
    private static List<string> GetHddDriveLetters(IReadOnlyList<DriveInventoryEntry> inventory) =>
        inventory.Where(drive => drive.MediaType == DriveMediaType.Hdd).SelectMany(drive => drive.DriveLetters).ToList();

    // Null means there is a hard drive with a letter, so there is something to analyze.
    internal static CheckResult? ExplainNothingToAnalyze(IReadOnlyList<DriveInventoryEntry> inventory)
    {
        if (inventory.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Windows didn't list any drives, so fragmentation couldn't be checked.");
        if (GetHddDriveLetters(inventory).Count > 0) return null;

        var unknown = inventory.Where(drive => drive.MediaType == DriveMediaType.Unspecified).SelectMany(drive => drive.DriveLetters).ToList();
        return unknown.Count > 0
            ? new CheckResult(CheckStatus.NotChecked, $"Windows doesn't say what kind of drive {string.Join(" ", unknown)} is on, so fragmentation couldn't be checked there.")
            : new CheckResult(CheckStatus.Pass, "No hard drive holds any of your files - fragmentation doesn't apply to solid-state drives.");
    }
}
