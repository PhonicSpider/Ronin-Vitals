using System.Management;
using Microsoft.Win32;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

/// <summary>
/// Creates a System Restore point before a confirmation-required fix. Creating one needs administrator
/// rights, which the app already holds from launch; if it somehow does not, the exe relaunches itself
/// elevated just for this call.
/// </summary>
public static class RestorePointService
{

    // SystemRestore.CreateRestorePoint constants (root\default).
    private const uint BeginSystemChange = 100;
    private const uint ModifySettings = 12;

    // Exit codes shared by the in-process call and the elevated helper.
    private const int ExitCreated = 0;
    private const int ExitFailed = 1;
    private const int ExitSystemRestoreDisabled = 2;
    private const int ExitThrottled = 3;

    private const string RestoreSettingsKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
    private const int ListingAttempts = 5;
    private static readonly TimeSpan ListingPause = TimeSpan.FromSeconds(1);

    public static async Task<RestorePointResult> CreateRestorePointAsync(string description)
    {
        if (ElevationService.IsElevated)
            return MapExitCode(await Task.Run(() => RunElevatedCreateRestorePoint(description)));

        var reply = await Task.Run(() => AdminAccess.Session.Run(AdminJobs.RestorePoint, PlainName(description)));

        if (reply.ExitCode is { } exitCode) return MapExitCode(exitCode);
        return reply.Error == AdminReply.Declined
            ? new RestorePointResult(RestorePointOutcome.ElevationDeclined, "You declined the administrator prompt, so no restore point was created.")
            : new RestorePointResult(RestorePointOutcome.Failed, $"Couldn't create a restore point: {reply.Error}");
    }

    /// <summary>The name as the helper accepts it: no line breaks or other control characters, and not too long.</summary>
    private static string PlainName(string description)
    {
        var plain = string.Concat(description.Select(character => char.IsControl(character) ? ' ' : character));
        return plain.Length > 200 ? plain[..200] : plain;
    }

    internal static RestorePointResult MapExitCode(int exitCode) => exitCode switch
    {
        ExitCreated => new RestorePointResult(RestorePointOutcome.Created, "A System Restore point was created."),
        ExitSystemRestoreDisabled => new RestorePointResult(RestorePointOutcome.SystemRestoreDisabled, "System Restore is turned off on this PC, so no restore point could be created."),
        ExitThrottled => new RestorePointResult(RestorePointOutcome.Throttled, "Windows makes only one new restore point a day, so this change relies on the one it made recently."),
        _ => new RestorePointResult(RestorePointOutcome.Failed, "Windows didn't make a restore point. System Restore may be turned off for the Windows drive (System Properties > System Protection)."),
    };

    /// <summary>Asks Windows for a restore point, then checks that one really exists. Returns an exit code (see MapExitCode); also run by the elevated helper from App.xaml.cs.</summary>
    public static int RunElevatedCreateRestorePoint(string description)
    {
        try
        {
            var startedUtc = DateTime.UtcNow;

            using var systemRestore = new ManagementClass(@"root\default", "SystemRestore", null);
            using var inParameters = systemRestore.GetMethodParameters("CreateRestorePoint");
            inParameters["Description"] = description;
            inParameters["RestorePointType"] = ModifySettings;
            inParameters["EventType"] = BeginSystemChange;

            using var result = systemRestore.InvokeMethod("CreateRestorePoint", inParameters, null);
            var returnValue = result is null ? 0u : Convert.ToUInt32(result["ReturnValue"]);
            if (returnValue != 0) return ExitFailed;

            return ExitCodeFor(WaitForOutcome(description, startedUtc));
        }
        catch (ManagementException exception) when (exception.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase))
        {
            return ExitSystemRestoreDisabled;
        }
        catch (Exception)
        {
            return ExitFailed; // any WMI failure just means no restore point was made
        }
    }

    /// <summary>Windows can take a moment to list a point it has just made, so look a few times before deciding it didn't.</summary>
    private static RestorePointOutcome WaitForOutcome(string description, DateTime startedUtc)
    {
        var minimumGap = ReadMinimumGap();
        var outcome = RestorePointOutcome.Failed;

        for (var attempt = 0; attempt < ListingAttempts; attempt++)
        {
            outcome = RestorePointRules.Classify(ReadRestorePoints(), description, startedUtc, DateTime.UtcNow, minimumGap);

            // A recent point means Windows skipped making a new one, and waiting will not change that.
            if (outcome is RestorePointOutcome.Created or RestorePointOutcome.Throttled) break;
            if (attempt < ListingAttempts - 1) Thread.Sleep(ListingPause);
        }

        return outcome;
    }

    /// <summary>
    /// Before a change is approved: a note saying so when Windows will skip a new restore point because one is recent.
    /// Null when a new one can be made, or when Windows can't be asked.
    /// </summary>
    public static Task<string?> DescribeRecentPointAsync() => Task.Run<string?>(() =>
    {
        try
        {
            return RestorePointRules.EarlierPointNotice(ReadRestorePoints(), DateTime.UtcNow, ReadMinimumGap(), TimeZoneInfo.Local);
        }
        catch (Exception)
        {
            return null; // the person is not blocked from approving a change just because the note couldn't be worked out
        }
    });

    /// <summary>The 64-bit registry view is read on purpose: a 32-bit build would otherwise look in the wrong place.</summary>
    private static TimeSpan ReadMinimumGap()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var settings = machine.OpenSubKey(RestoreSettingsKey);
        return RestorePointRules.MinimumGapFrom(settings?.GetValue("SystemRestorePointCreationFrequency"));
    }

    /// <summary>Every restore point Windows lists, with its creation time in UTC.</summary>
    public static IReadOnlyList<RestorePointRecord> ReadRestorePoints()
    {
        using var searcher = new ManagementObjectSearcher(@"root\default", "SELECT Description, CreationTime FROM SystemRestore");
        using var found = searcher.Get();

        var points = new List<RestorePointRecord>();
        foreach (var item in found)
        {
            using (item)
            {
                var created = ManagementDateTimeConverter.ToDateTime(Convert.ToString(item["CreationTime"]));
                points.Add(new RestorePointRecord(Convert.ToString(item["Description"]) ?? string.Empty, created.ToUniversalTime()));
            }
        }

        return points;
    }

    internal static int ExitCodeFor(RestorePointOutcome outcome) => outcome switch
    {
        RestorePointOutcome.Created => ExitCreated,
        RestorePointOutcome.Throttled => ExitThrottled,
        _ => ExitFailed,
    };
}
