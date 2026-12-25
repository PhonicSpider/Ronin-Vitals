using System.Management;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

/// <summary>
/// Reads the failure warnings and bad-sector counters that SATA hard drives and solid-state drives keep about themselves (SMART).
/// Read-only WMI queries in the root\wmi namespace, which Windows only answers for administrators; nothing is written to a drive.
/// </summary>
public static class SmartDiagnosticsService
{
    private const string Namespace = @"root\wmi";

    public static CheckResult CheckFailurePrediction()
    {
        const string techCommand = "Get-CimInstance -Namespace root\\wmi -ClassName MSStorageDriver_FailurePredictStatus, MSStorageDriver_ATAPISmartData";
        if (!ElevationService.IsElevated)
            return AdminAccess.Check(AdminJobs.FailurePrediction, new CheckResult(CheckStatus.NotChecked, "Asking the drives about their own failure warnings needs administrator rights.", techCommand));

        try
        {
            var drives = ReadDrives();
            return SmartRules.Judge(drives) with { TechCommand = techCommand, TechDetail = SmartRules.Describe(drives), Tables = SmartRules.BuildTables(drives) };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't ask the drives about their own failure warnings.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static IReadOnlyList<SmartDrive> ReadDrives()
    {
        var predictions = ReadPredictions();
        var attributeLists = ReadAttributeLists();
        var modelsByDevicePath = ReadModelsByDevicePath();

        var answered = predictions.Keys.Union(attributeLists.Keys)
            .Select(instanceName => new SmartDrive(
                modelsByDevicePath.GetValueOrDefault(SmartRules.ToDevicePath(instanceName)) ?? SmartRules.ToDevicePath(instanceName),
                predictions.TryGetValue(instanceName, out var predicted) ? predicted : null,
                attributeLists.TryGetValue(instanceName, out var attributes) ? attributes : []))
            .ToList();
        return SmartRules.WithSilentDrives(answered, modelsByDevicePath.Values);
    }

    private static Dictionary<string, bool> ReadPredictions()
    {
        var predictions = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Query("SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus"))
        {
            using (row)
            {
                if (row["InstanceName"] is string name && row["PredictFailure"] is bool predicted) predictions[name] = predicted;
            }
        }
        return predictions;
    }

    private static Dictionary<string, IReadOnlyList<SmartAttribute>> ReadAttributeLists()
    {
        var lists = new Dictionary<string, IReadOnlyList<SmartAttribute>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Query("SELECT InstanceName, VendorSpecific FROM MSStorageDriver_ATAPISmartData"))
        {
            using (row)
            {
                if (row["InstanceName"] is string name && row["VendorSpecific"] is byte[] data) lists[name] = SmartRules.ParseAttributes(data);
            }
        }
        return lists;
    }

    /// <summary>Model names by device path, so a reading can be shown under the name on the drive's label.</summary>
    private static Dictionary<string, string> ReadModelsByDevicePath()
    {
        var models = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var searcher = new ManagementObjectSearcher("SELECT Model, PNPDeviceID FROM Win32_DiskDrive");
        foreach (ManagementBaseObject drive in searcher.Get())
        {
            using (drive)
            {
                if (drive["PNPDeviceID"] is string path && drive["Model"] is string model) models[path] = model;
            }
        }
        return models;
    }

    /// <summary>
    /// Runs a query in the root\wmi namespace. A PC whose drives don't provide a class (NVMe-only machines, for example) has none of
    /// these rows, which is an answer rather than an error, so "class not found" and "not supported" return nothing.
    /// </summary>
    private static IReadOnlyList<ManagementBaseObject> Query(string query)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Namespace, query);
            return searcher.Get().Cast<ManagementBaseObject>().ToList();
        }
        catch (ManagementException exception) when (exception.ErrorCode is ManagementStatus.InvalidClass or ManagementStatus.NotSupported)
        {
            return [];
        }
    }
}
