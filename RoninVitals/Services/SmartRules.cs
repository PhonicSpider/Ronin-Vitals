using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>One counter from a drive's self-monitoring (SMART) list. <see cref="RawValue"/> is the drive's own count, not a score.</summary>
public sealed record SmartAttribute(int Id, long RawValue);

/// <summary>What one drive says about itself. <see cref="FailurePredicted"/> is null when the drive didn't answer that question.</summary>
public sealed record SmartDrive(string Name, bool? FailurePredicted, IReadOnlyList<SmartAttribute> Attributes);

/// <summary>
/// Reads and judges the drives' own failure warnings and bad-sector counters, with no machine access so it can be tested with
/// sample data. Only the counters that research on large fleets of drives ties to coming failure are judged; the vendor-specific
/// ones (error rates, wear scores) mean different things on different makes, so they are left alone.
/// </summary>
public static class SmartRules
{
    public const int ReallocatedSectorsId = 5;
    public const int PowerOnHoursId = 9;
    public const int ReportedUncorrectableId = 187;
    public const int TemperatureId = 194;
    public const int PendingSectorsId = 197;
    public const int OfflineUncorrectableId = 198;
    public const int CableErrorsId = 199;

    /// <summary>Remapped sectors in the low hundreds are a drive wearing out rather than a one-off blemish.</summary>
    public const long ManyRemappedSectors = 100;

    private const int RevisionBytes = 2;
    private const int AttributeBytes = 12;
    private const int AttributeSlots = 30;
    private const int RawValueOffset = 5;

    /// <summary>
    /// Reads the attribute list the drive hands Windows: a 2-byte revision, then 30 slots of 12 bytes (id, flags, current, worst,
    /// 6-byte raw count, spare). The raw count is read as its low 4 bytes, because some makers pack extra detail into the top bytes.
    /// </summary>
    public static IReadOnlyList<SmartAttribute> ParseAttributes(byte[] data)
    {
        var attributes = new List<SmartAttribute>();
        for (var slot = 0; slot < AttributeSlots; slot++)
        {
            var offset = RevisionBytes + slot * AttributeBytes;
            if (offset + AttributeBytes > data.Length) break;

            var id = data[offset];
            if (id == 0) continue;
            attributes.Add(new SmartAttribute(id, BitConverter.ToUInt32(data, offset + RawValueOffset)));
        }
        return attributes;
    }

    /// <summary>
    /// Windows names the drive's connection ("SCSI\DISK&amp;VEN_...\4&amp;735D2F3&amp;0&amp;000200_0"); the same text without the trailing
    /// "_0" is the device path of the matching drive, which is how a reading is tied to a model name.
    /// </summary>
    public static string ToDevicePath(string instanceName)
    {
        var suffixStart = instanceName.LastIndexOf('_');
        return suffixStart > 0 && instanceName[(suffixStart + 1)..].All(char.IsAsciiDigit) ? instanceName[..suffixStart] : instanceName;
    }

    /// <summary>
    /// Adds the drives Windows lists but that answered neither question, so they are named instead of quietly missing. Two drives
    /// of one model count separately.
    /// </summary>
    public static IReadOnlyList<SmartDrive> WithSilentDrives(IReadOnlyList<SmartDrive> answered, IEnumerable<string> allModels)
    {
        var unmatched = answered.Select(drive => drive.Name).ToList();
        var silent = allModels.Where(model => !unmatched.Remove(model)).Select(model => new SmartDrive(model, null, []));
        return [.. answered.Concat(silent).OrderBy(drive => drive.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public static CheckResult Judge(IReadOnlyList<SmartDrive> drives)
    {
        var silent = drives.Where(drive => drive.FailurePredicted is null && drive.Attributes.Count == 0).ToList();
        var result = JudgeAnswered([.. drives.Where(drive => !silent.Contains(drive))]);
        if (silent.Count == 0 || result.Status == CheckStatus.NotChecked) return result;

        var missing = $"No answer from {string.Join(", ", silent.Select(drive => drive.Name))}, so {Plural(silent.Count, "it wasn't", "they weren't")} judged.";
        return result with { ResultText = $"{result.ResultText} {missing}" };
    }

    private static CheckResult JudgeAnswered(IReadOnlyList<SmartDrive> drives)
    {
        if (drives.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Windows can't read your drives' own failure warnings (solid-state drives that plug into the motherboard, called NVMe, usually don't share them), so there's nothing more to check here.");

        var findings = drives.Select(drive => (Drive: drive, Problem: FindProblem(drive))).Where(entry => entry.Problem is not null).ToList();
        if (findings.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"{drives.Count} {Plural(drives.Count, "drive reports", "drives report")} no failure warning and no bad sectors.");

        var status = findings.Any(entry => entry.Problem!.Status == CheckStatus.Bad) ? CheckStatus.Bad : CheckStatus.Warn;
        var advice = status == CheckStatus.Bad ? " Back up what matters now." : string.Empty;
        return new CheckResult(status, string.Join("; ", findings.Select(entry => $"{entry.Drive.Name} {entry.Problem!.Text}")) + "." + advice);
    }

    private sealed record Problem(CheckStatus Status, string Text);

    private static Problem? FindProblem(SmartDrive drive)
    {
        if (drive.FailurePredicted == true)
            return new Problem(CheckStatus.Bad, "says it expects to fail soon");

        var pending = RawValue(drive, PendingSectorsId);
        var unreadable = RawValue(drive, OfflineUncorrectableId);
        if (pending > 0 || unreadable > 0)
            return new Problem(CheckStatus.Bad, $"has {pending + unreadable} {Sectors(pending + unreadable)} it can't read reliably, so some data may already be damaged");

        var remapped = RawValue(drive, ReallocatedSectorsId);
        if (remapped >= ManyRemappedSectors)
            return new Problem(CheckStatus.Bad, $"has moved data away from {remapped} damaged sectors and is wearing out");
        if (remapped > 0)
            return new Problem(CheckStatus.Warn, $"has moved data away from {remapped} damaged {Sectors(remapped)}; a few can be harmless, but watch whether the number grows");

        if (RawValue(drive, ReportedUncorrectableId) > 0)
            return new Problem(CheckStatus.Warn, "has reported read errors it couldn't fix");

        return null;
    }

    private static string Sectors(long count) => count == 1 ? "sector" : "sectors";

    private static long RawValue(SmartDrive drive, int attributeId) =>
        drive.Attributes.FirstOrDefault(attribute => attribute.Id == attributeId)?.RawValue ?? 0;

    private static string ShowCount(SmartDrive drive, int attributeId) =>
        drive.Attributes.Any(attribute => attribute.Id == attributeId)
            ? RawValue(drive, attributeId).ToString(CultureInfo.InvariantCulture)
            : "Not reported";

    public static string Describe(IReadOnlyList<SmartDrive> drives) =>
        drives.Count == 0
            ? "No drives answered."
            : string.Join("; ", drives.Select(drive =>
                $"{drive.Name}: failure predicted {(drive.FailurePredicted is { } predicted ? (predicted ? "yes" : "no") : "unknown")}, " +
                $"remapped {ShowCount(drive, ReallocatedSectorsId)}, pending {ShowCount(drive, PendingSectorsId)}, unreadable {ShowCount(drive, OfflineUncorrectableId)}"));

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<SmartDrive> drives)
    {
        if (drives.Count == 0) return [];

        var rows = drives.Select(drive => new ReportRow(
            [
                drive.Name,
                drive.FailurePredicted is { } predicted ? (predicted ? "Yes, expects to fail" : "No") : "Not reported",
                ShowCount(drive, ReallocatedSectorsId),
                ShowCount(drive, PendingSectorsId),
                ShowCount(drive, OfflineUncorrectableId),
                ShowCount(drive, CableErrorsId),
                DescribeHoursPoweredOn(drive),
                DescribeTemperature(drive),
            ],
            FindProblem(drive) is null ? ReportRowEmphasis.Normal : ReportRowEmphasis.Notable)).ToList();

        return [new ReportTable("What the drives' own monitoring says",
            ["Drive", "Expects to fail", "Damaged sectors moved", "Sectors waiting to be moved", "Sectors it can't read", "Cable errors", "Time powered on", "Temperature"],
            rows,
            Note: "These are counts the drive keeps itself. Sectors waiting to be moved or that can't be read are the most serious. Cable errors that keep rising point to a loose or poor cable rather than a failing drive.")];
    }

    private static string DescribeHoursPoweredOn(SmartDrive drive)
    {
        if (!drive.Attributes.Any(attribute => attribute.Id == PowerOnHoursId)) return "Not reported";
        var years = RawValue(drive, PowerOnHoursId) / 8760.0;
        return years < 1 ? $"{RawValue(drive, PowerOnHoursId) / 24} days" : $"{years:0.0} years";
    }

    /// <summary>The temperature counter keeps the current reading in its lowest byte; the higher bytes hold lifetime minimum and maximum on some drives.</summary>
    private static string DescribeTemperature(SmartDrive drive) =>
        drive.Attributes.Any(attribute => attribute.Id == TemperatureId) ? $"{RawValue(drive, TemperatureId) & 0xFF} °C" : "Not reported";
}
