using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>A device Windows lists with a problem, as Device Manager would show it. <see cref="ErrorCode"/> is Device Manager's own code.</summary>
public sealed record DeviceProblem(string Name, string? DeviceClass, int ErrorCode);

/// <summary>
/// Judges the devices that Device Manager shows with a warning, with no machine access so it can be tested with sample data.
/// A missing or broken driver on the graphics card or a drive controller is a bigger deal than on a webcam.
/// </summary>
public static class DeviceProblemRules
{
    /// <summary>Codes that aren't faults: the device was turned off on purpose, isn't plugged in, or was prepared for removal.</summary>
    private static readonly HashSet<int> NotAFault = [22, 45, 47];

    private static readonly HashSet<string> CriticalClasses = new(StringComparer.OrdinalIgnoreCase) { "Display", "DiskDrive", "SCSIAdapter", "HDC" };

    public static bool IsFault(int errorCode) => errorCode != 0 && !NotAFault.Contains(errorCode);

    public static bool IsCritical(DeviceProblem problem) => problem.DeviceClass is not null && CriticalClasses.Contains(problem.DeviceClass);

    /// <summary>What Device Manager's code means, in plain words that read after the device's name.</summary>
    public static string DescribeCode(int errorCode) => errorCode switch
    {
        1 => "isn't set up correctly",
        3 => "ran short of memory",
        10 => "can't start",
        12 => "conflicts with another device",
        14 => "needs the PC restarted",
        18 => "needs its driver reinstalled",
        19 => "has damaged settings",
        24 => "isn't working properly",
        28 => "has no driver installed",
        29 => "was turned off by the PC's firmware",
        31 => "can't load its driver",
        32 => "has its driver turned off",
        37 => "has a driver that failed to start",
        39 => "has a driver that is damaged or missing",
        41 => "has a driver that loaded but can't find the hardware",
        43 => "stopped itself after reporting a problem",
        44 => "was stopped by a program",
        48 => "has a driver that Windows blocked",
        52 => "has a driver that isn't signed",
        54 => "failed while starting up",
        _ => $"has a problem (code {errorCode})",
    };

    /// <summary>Device Manager's class name in words, for the report.</summary>
    public static string DescribeClass(string? deviceClass) => deviceClass?.ToLowerInvariant() switch
    {
        "display" => "Graphics",
        "net" => "Network",
        "diskdrive" => "Drive",
        "scsiadapter" or "hdc" => "Drive controller",
        "media" => "Sound or video",
        "usb" => "USB",
        "bluetooth" => "Bluetooth",
        "hidclass" => "Input device",
        "camera" or "image" => "Camera",
        "monitor" => "Monitor",
        "system" => "System device",
        "processor" => "Processor",
        null or "" => "Other",
        _ => deviceClass!,
    };

    public static CheckResult Judge(IReadOnlyList<DeviceProblem> problems)
    {
        var faults = problems.Where(problem => IsFault(problem.ErrorCode)).ToList();
        if (faults.Count == 0)
            return new CheckResult(CheckStatus.Pass, "Device Manager shows no devices with problems.");

        var status = faults.Any(IsCritical) ? CheckStatus.Bad : CheckStatus.Warn;
        var names = Examples(faults.Select(problem => problem.Name));
        return new CheckResult(status,
            $"Device Manager shows {faults.Count} {Plural(faults.Count, "device", "devices")} with a problem: {names}. A device without a working driver doesn't do its job.");
    }

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<DeviceProblem> problems)
    {
        var faults = problems.Where(problem => IsFault(problem.ErrorCode)).ToList();
        if (faults.Count == 0) return [];

        var rows = faults
            .OrderByDescending(IsCritical).ThenBy(problem => problem.Name, StringComparer.OrdinalIgnoreCase)
            .Select(problem => new ReportRow(
                [
                    problem.Name,
                    DescribeClass(problem.DeviceClass),
                    StartWithCapital(DescribeCode(problem.ErrorCode)),
                    problem.ErrorCode.ToString(CultureInfo.InvariantCulture),
                ],
                IsCritical(problem) ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable("Devices with a problem", ["Device", "Kind", "What Windows says", "Code"], rows,
            Note: "These are the devices that show a yellow warning in Device Manager. The code is Device Manager's own and can be searched online.")];
    }

    private static string StartWithCapital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    public static string DescribeProblems(IReadOnlyList<DeviceProblem> problems) =>
        problems.Count(problem => IsFault(problem.ErrorCode)) == 0
            ? "No devices with a problem code."
            : string.Join("; ", problems.Where(problem => IsFault(problem.ErrorCode)).Select(problem => $"{problem.Name} (code {problem.ErrorCode})"));
}
