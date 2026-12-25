using RoninVitals.Analyzer;

namespace RoninVitals.Services.Admin;

/// <summary>
/// The whole of what the elevated helper will do. Nothing is added from outside, and no job takes a command, a script, a
/// registry path or a file path.
/// </summary>
internal sealed class AdminJobs(IReadOnlyDictionary<string, AdminJobs.Job> jobs)
{
    public const string SystemFiles = "system-files";
    public const string DiskFlags = "disk-flags";
    public const string FailurePrediction = "failure-prediction";
    public const string DriveWear = "drive-wear";
    public const string DriveTemperature = "drive-temperature";
    public const string SleepBlockers = "sleep-blockers";
    public const string Fragmentation = "fragmentation";
    public const string SafeMode = "safe-mode";
    public const string RestorePoint = "restore-point";
    public const string FlushDns = "flush-dns";
    public const string RenewIp = "renew-ip";
    public const string SyncClock = "sync-clock";
    public const string UpdateDefender = "update-defender";
    public const string WifiPower = "wifi-power";
    public const string MachineSetting = "machine-setting";

    public const string FastScan = "fast-scan";

    /// <summary>Does nothing: it only brings up the prompt, for a screen that is itself for administrators.</summary>
    public const string Confirm = "confirm";
    public const string ComponentStore = "component-store";
    public const string StartupTime = "startup-time";

    /// <summary>Sent while a job runs, to stop it. Only the jobs that report as they go can be stopped.</summary>
    public const string Cancel = "cancel";

    public const string ValueRefused = "That value is not allowed for this job.";

    private const int MaxRestorePointName = 200;

    /// <summary>A job, and the test its value must pass. Without a test it takes no value at all.</summary>
    internal sealed record Job(
        Func<string?, AdminReply>? Run = null,
        Func<string, bool>? Accepts = null,
        Func<string?, Action<AdminReply>, CancellationToken, AdminOutcome>? Stream = null);

    public static AdminJobs ForThisPc() => Checked(new Dictionary<string, Job>
    {
        [Confirm] = new(_ => new(ExitCode: 0)),
        [ComponentStore] = new(_ => new(SystemIntegrityService.CheckComponentStore())),
        [StartupTime] = new(_ => new(BootDiagnosticsService.CheckStartupTime())),
        [SystemFiles] = new(_ => new(SystemIntegrityService.CheckSystemFiles())),
        [DiskFlags] = new(_ => new(BootDiagnosticsService.CheckDiskFlags())),
        [FailurePrediction] = new(_ => new(SmartDiagnosticsService.CheckFailurePrediction())),
        [DriveWear] = new(_ => new(DriveDiagnosticsService.CheckDriveWear())),
        [DriveTemperature] = new(_ => new(DriveDiagnosticsService.CheckDriveTemperature())),
        [SleepBlockers] = new(_ => new(SleepDiagnosticsService.CheckSleepBlockers())),
        [Fragmentation] = new(_ => new(DriveFragmentationService.CheckFragmentation())),
        [SafeMode] = new(_ => new(ExitCode: BootDiagnosticsService.ReadSafeModeExitCode())),
        [RestorePoint] = new(name => new(ExitCode: RestorePointService.RunElevatedCreateRestorePoint(name!)), IsRestorePointName),
        [FlushDns] = new(_ => Fixed(NetworkDiagnosticsService.FlushDnsAsync())),
        [RenewIp] = new(_ => Fixed(NetworkDiagnosticsService.RenewIpAsync())),
        [SyncClock] = new(_ => Fixed(WebAccessDiagnosticsService.SyncClockAsync())),
        [UpdateDefender] = new(_ => Fixed(SecurityScanService.UpdateDefenderDefinitionsAsync())),
        [WifiPower] = new(modes => Fixed(WifiDiagnosticsService.SetPowerSavingAsync(modes!)), IsPowerModes),
        [MachineSetting] = new(argument => WriteSetting(DebloatAdminRules.Decode(argument!)!), argument => DebloatAdminRules.Decode(argument) is not null),
        [FastScan] = new(Stream: (drive, send, cancel) => ScanDrive(drive!, send, cancel), Accepts: IsDriveRoot),
    });

    public static AdminJobs Checked(IReadOnlyDictionary<string, Job> jobs) => new(jobs);

    public static bool IsDriveRoot(string path) => path.Length == 3 && char.IsAsciiLetter(path[0]) && path.EndsWith(@":\", StringComparison.Ordinal);

    private static AdminOutcome ScanDrive(string drive, Action<AdminReply> send, CancellationToken cancel)
    {
        var tree = new NtfsVolumeScanner().ScanAsync(drive, line => send(new AdminReply(Progress: line)), new Send(send), cancel).GetAwaiter().GetResult();
        return new AdminOutcome(new AdminReply(ExitCode: 0), stream => DiskTreeWire.Write(stream, tree));
    }

    private sealed class Send(Action<AdminReply> send) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => send(new AdminReply(Progress: "items", Count: value.ItemsCounted));
    }

    private static AdminReply Fixed(Task<bool> fix) => new(ExitCode: fix.GetAwaiter().GetResult() ? 0 : 1);

    private static AdminReply WriteSetting(DebloatWrite write)
    {
        var machine = new WindowsDebloatMachine();
        var setting = write.Setting;
        if (write.Value is null) machine.DeleteValue(setting.Root, setting.KeyPath, setting.ValueName);
        else machine.WriteValue(setting.Root, setting.KeyPath, setting.ValueName, write.Value);
        return new AdminReply(ExitCode: 0);
    }

    private readonly IReadOnlyDictionary<string, Job> _jobs = jobs;
    private Lazy<string?>? _refusal;

    /// <summary>
    /// Every job first needs <paramref name="problem"/> to find nothing; what it finds is the answer instead. It is looked for once,
    /// at the first job, so the app isn't kept waiting to connect.
    /// </summary>
    public AdminJobs Behind(Func<string?> problem)
    {
        _refusal = new Lazy<string?>(problem);
        return this;
    }

    public static bool IsPowerModes(string argument) =>
        argument.Length == 3 && argument[0] is >= '0' and <= '3' && argument[1] == ',' && argument[2] is >= '0' and <= '3';

    public static bool IsRestorePointName(string name) => name.Length is > 0 and <= MaxRestorePointName && !name.Any(char.IsControl);

    /// <summary>Refuses anything off the list, and a value where none is wanted or a bad or missing one where it is.</summary>
    public AdminOutcome Run(AdminRequest request, Action<AdminReply> send, CancellationToken cancel)
    {
        if (!_jobs.TryGetValue(request.Job, out var job)) return new(new AdminReply(Error: "That job is not on the list."));

        if (_refusal?.Value is { } refused) return new(new AdminReply(Error: refused));

        var argument = request.Argument;
        if (!(job.Accepts is { } accepts ? argument is not null && accepts(argument) : argument is null)) return new(new AdminReply(Error: ValueRefused));

        try
        {
            return job.Stream is { } stream ? stream(argument, send, cancel) : new(job.Run!(argument));
        }
        catch (OperationCanceledException)
        {
            return new(new AdminReply(Error: "Cancelled."));
        }
        catch (Exception exception)
        {
            // The helper stays up: one failed job must not cost the person another prompt.
            return new(new AdminReply(Error: CheckText.DescribeException(exception)));
        }
    }
}

/// <summary>A job's answer, and what is written to the pipe after it.</summary>
internal sealed record AdminOutcome(AdminReply Reply, Action<System.IO.Stream>? Body = null);
