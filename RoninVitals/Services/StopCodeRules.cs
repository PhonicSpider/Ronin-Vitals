using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>What Windows calls a blue screen's stop code and, in plain words, what usually causes it.</summary>
public sealed record StopCodeInfo(string Name, string Meaning);

/// <summary>One blue screen Windows recorded, with the stop code it showed (for example 0x0000009f).</summary>
public sealed record BlueScreen(DateTime Time, string StopCode);

/// <summary>Turns blue-screen stop codes into names and plain-language causes. Pure, so it can be tested with sample codes.</summary>
public static class StopCodeRules
{
    private static readonly Dictionary<uint, StopCodeInfo> KnownCodes = new()
    {
        [0x0A] = new("IRQL_NOT_LESS_OR_EQUAL", "A driver or faulty memory touched memory it shouldn't have."),
        [0x19] = new("BAD_POOL_HEADER", "Windows found damaged memory bookkeeping, usually from a driver or faulty memory."),
        [0x1A] = new("MEMORY_MANAGEMENT", "Windows found a serious problem with memory. Faulty memory is the most common cause."),
        [0x1E] = new("KMODE_EXCEPTION_NOT_HANDLED", "A driver or system component hit an error it couldn't recover from."),
        [0x23] = new("FAT_FILE_SYSTEM", "Windows found damage in the file system of a FAT drive."),
        [0x24] = new("NTFS_FILE_SYSTEM", "Windows found damage in the file system of an NTFS drive."),
        [0x3B] = new("SYSTEM_SERVICE_EXCEPTION", "A driver (often the graphics driver) or a system file failed while running."),
        [0x4E] = new("PFN_LIST_CORRUPT", "Windows' memory page list was damaged, by a driver or faulty memory."),
        [0x50] = new("PAGE_FAULT_IN_NONPAGED_AREA", "Windows tried to use memory that wasn't there. Faulty memory or a driver is the usual cause."),
        [0x77] = new("KERNEL_STACK_INPAGE_ERROR", "Windows couldn't read something it needed from a drive."),
        [0x7A] = new("KERNEL_DATA_INPAGE_ERROR", "Windows couldn't read something it needed from a drive. A failing drive or loose cable is the usual cause."),
        [0x7B] = new("INACCESSIBLE_BOOT_DEVICE", "Windows lost access to the drive it starts from: a storage driver, a cable, or a changed storage mode in the BIOS."),
        [0x7E] = new("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", "A driver hit an error it couldn't recover from."),
        [0x8E] = new("KERNEL_MODE_EXCEPTION_NOT_HANDLED", "A driver or system component hit an error it couldn't recover from."),
        [0x9F] = new("DRIVER_POWER_STATE_FAILURE", "A driver didn't handle sleep, wake or shut down properly. Often seen after the PC has been asleep."),
        [0xA5] = new("ACPI_BIOS_ERROR", "The BIOS doesn't follow the rules Windows expects. A BIOS update from the maker often fixes it."),
        [0xBE] = new("ATTEMPTED_WRITE_TO_READONLY_MEMORY", "A driver tried to change memory that is protected."),
        [0xC2] = new("BAD_POOL_CALLER", "A driver asked for memory in a way that isn't allowed."),
        [0xC4] = new("DRIVER_VERIFIER_DETECTED_VIOLATION", "A driver broke a rule Windows checks for."),
        [0xC5] = new("DRIVER_CORRUPTED_EXPOOL", "A driver damaged Windows' memory."),
        [0xD1] = new("DRIVER_IRQL_NOT_LESS_OR_EQUAL", "A driver touched memory it shouldn't have. The cause is usually a driver, often for a network or graphics device."),
        [0xEA] = new("THREAD_STUCK_IN_DEVICE_DRIVER", "A driver, usually the graphics driver, got stuck and Windows had to stop."),
        [0xEF] = new("CRITICAL_PROCESS_DIED", "A process Windows can't run without stopped. Damaged system files, a failing drive or a bad update are the usual causes."),
        [0xF4] = new("CRITICAL_OBJECT_TERMINATION", "A process Windows can't run without was cut off, most often because a drive stopped answering."),
        [0xFC] = new("ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY", "A driver tried to run code from memory that is protected."),
        [0x109] = new("CRITICAL_STRUCTURE_CORRUPTION", "Windows found something changed that should never change, which can be a driver, faulty memory or malware."),
        [0x116] = new("VIDEO_TDR_FAILURE", "The graphics driver stopped answering and couldn't be restarted."),
        [0x117] = new("VIDEO_TDR_TIMEOUT_DETECTED", "The graphics driver took too long to answer."),
        [0x124] = new("WHEA_UNCORRECTABLE_ERROR", "The hardware reported an error it couldn't fix: the processor, memory, motherboard or a PCI Express device such as the graphics card."),
        [0x133] = new("DPC_WATCHDOG_VIOLATION", "A driver, often for a drive or the network, took too long and Windows gave up waiting."),
        [0x139] = new("KERNEL_SECURITY_CHECK_FAILURE", "Windows found damaged data, from a driver or faulty memory."),
        [0x141] = new("VIDEO_ENGINE_TIMEOUT_DETECTED", "The graphics card stopped answering."),
        [0x154] = new("UNEXPECTED_STORE_EXCEPTION", "Windows' memory store hit an error. A failing drive or an out-of-date driver is the usual cause."),
    };

    /// <summary>The name and cause for a stop code written as 0x0000009f, 0x9F or 9f, or null when Vitals doesn't know that code.</summary>
    public static StopCodeInfo? Describe(string? stopCode)
    {
        if (stopCode is null) return null;
        var digits = stopCode.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? stopCode[2..] : stopCode;
        return uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number)
            ? KnownCodes.GetValueOrDefault(number)
            : null;
    }

    /// <summary>"DRIVER_POWER_STATE_FAILURE" for a known code, or the code itself when it isn't one Vitals knows.</summary>
    public static string NameOf(string stopCode) => Describe(stopCode)?.Name ?? stopCode;

    /// <summary>Each blue screen with its code, Windows' name for it and what usually causes it, newest first.</summary>
    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<BlueScreen> blueScreens, int lookbackDays)
    {
        if (blueScreens.Count == 0) return [];

        var rows = blueScreens
            .OrderByDescending(screen => screen.Time)
            .Select(screen =>
            {
                var info = Describe(screen.StopCode);
                return new ReportRow(
                    [screen.Time.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture), screen.StopCode, info?.Name ?? "Not a code Vitals knows", info?.Meaning ?? "Search the stop code online with the name of your PC's maker to find what it points to."],
                    ReportRowEmphasis.Notable);
            })
            .ToList();

        return [new ReportTable($"Blue screens in the last {lookbackDays} days", ["When", "Stop code", "Name", "What usually causes it"], rows,
            Note: "A stop code says what Windows was doing when it gave up, not which part is at fault. The same code from different causes is common, so look at the other findings in this report too.")];
    }

    /// <summary>The stop codes that repeat, so the result can say "this code three times" rather than listing each one.</summary>
    public static string DescribeRepeats(IReadOnlyList<BlueScreen> blueScreens)
    {
        var repeated = blueScreens
            .GroupBy(screen => screen.StopCode, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .OrderByDescending(group => group.Count())
            .Select(group => $"{NameOf(group.Key)} {group.Count()} {Plural(group.Count(), "time", "times")}")
            .ToList();
        return repeated.Count == 0 ? string.Empty : $" The same stop code came back: {Examples(repeated, 2)}.";
    }
}
