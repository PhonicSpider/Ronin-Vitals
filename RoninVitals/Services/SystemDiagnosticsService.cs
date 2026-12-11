using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Real, read-only system diagnostics: CPU/RAM snapshots, free disk space, startup program
/// count (registry Run keys + Startup folder), a Windows service status check, and a rough
/// top-CPU-consumer scan. Every check here only reads - nothing writes to the registry,
/// filesystem, or service control manager, so nothing here can brick anything or trip
/// BitLocker (which reacts to boot/TPM/partition changes, not process/registry reads).
/// </summary>
public static class SystemDiagnosticsService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    private static long ToTicks(FILETIME ft) => ((long)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    private const int CpuSampleMilliseconds = 1000;
    private const int DiskSampleMilliseconds = 1000;

    /// <summary>Averages the load over a second, which a passing spike can't skew. Blocks while it does, so only call from a background thread.</summary>
    public static CheckResult CheckCpuLoad() => CheckCpuLoad(includeBusiestPrograms: true);

    /// <summary>The same reading; pass false when the card already lists the busiest programs elsewhere, to keep the report from repeating it.</summary>
    public static CheckResult CheckCpuLoad(bool includeBusiestPrograms)
    {
        var processesBefore = includeBusiestPrograms ? SnapshotProcessorTimes() : null;
        var processClock = Stopwatch.StartNew();
        if (!GetSystemTimes(out var idle1, out var kernel1, out var user1))
            return new CheckResult(CheckStatus.Warn, "Couldn't read CPU usage on this system.");

        Thread.Sleep(CpuSampleMilliseconds);

        if (!GetSystemTimes(out var idle2, out var kernel2, out var user2))
            return new CheckResult(CheckStatus.Warn, "Couldn't read CPU usage on this system.");

        var idleDelta = ToTicks(idle2) - ToTicks(idle1);
        var totalDelta = (ToTicks(kernel2) + ToTicks(user2)) - (ToTicks(kernel1) + ToTicks(user1));
        var busy = totalDelta <= 0 ? 0 : 100.0 * (totalDelta - idleDelta) / totalDelta;
        busy = Math.Clamp(busy, 0, 100);

        const string techCommand = "Get-Counter '\\Processor(_Total)\\% Processor Time'";
        var detail = $"{busy:0.0}% busy, averaged over {CpuSampleMilliseconds} ms across {Environment.ProcessorCount} logical processors.";
        var tables = processesBefore is null ? [] : PerformanceRules.BuildBusiestProgramsTables(MeasureProcessCpu(processesBefore, processClock));
        return busy switch
        {
            < 70 => new CheckResult(CheckStatus.Pass, $"CPU usage is normal ({busy:0}%).", techCommand, detail, tables),
            < 90 => new CheckResult(CheckStatus.Warn, $"CPU usage is elevated ({busy:0}%).", techCommand, detail, tables),
            _ => new CheckResult(CheckStatus.Bad, $"CPU usage is very high ({busy:0}%).", techCommand, detail, tables),
        };
    }

    private sealed record ProcessSnapshot(string Name, TimeSpan ProcessorTime);

    /// <summary>Each program's total processor time so far, by process id. Protected or exiting programs are skipped.</summary>
    private static Dictionary<int, ProcessSnapshot> SnapshotProcessorTimes()
    {
        var ownProcessId = Environment.ProcessId;
        var snapshot = new Dictionary<int, ProcessSnapshot>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == ownProcessId || IsSystemProcess(process.ProcessName)) continue;
                try { snapshot[process.Id] = new ProcessSnapshot(process.ProcessName, process.TotalProcessorTime); }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException) { /* protected or already exited: skip */ }
            }
        }
        return snapshot;
    }

    /// <summary>
    /// Processor use since <paramref name="before"/>, as a share of the whole PC, over the time <paramref name="clock"/> has been
    /// running (it was started right after <paramref name="before"/> was taken). A process id reused by a new program is ignored.
    /// </summary>
    private static List<ProcessCpuUse> MeasureProcessCpu(Dictionary<int, ProcessSnapshot> before, Stopwatch clock)
    {
        var after = SnapshotProcessorTimes();
        var wholePc = clock.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        return after
            .Where(entry => before.TryGetValue(entry.Key, out var earlier) && earlier.Name == entry.Value.Name)
            .Select(entry => new ProcessCpuUse(entry.Value.Name, 100.0 * (entry.Value.ProcessorTime - before[entry.Key].ProcessorTime).TotalMilliseconds / wholePc))
            .Where(use => use.CpuPercent > 0)
            .ToList();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    /// <summary>The installed memory Windows can use, or 0 when Windows doesn't answer. Unlike the runtime's own figure, a 32-bit process still sees all of it.</summary>
    internal static long ReadTotalPhysicalBytes()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? (long)status.ullTotalPhys : 0;
    }

    public static CheckResult CheckMemoryUsage() => CheckMemoryUsage(includeBiggestPrograms: true);

    /// <summary>The same reading; pass false when the card already lists the biggest memory users elsewhere, to keep the report from repeating it.</summary>
    public static CheckResult CheckMemoryUsage(bool includeBiggestPrograms)
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status))
            return new CheckResult(CheckStatus.Warn, "Couldn't read memory usage on this system.");

        const string techCommand = "Get-CimInstance Win32_OperatingSystem | Select TotalVisibleMemorySize,FreePhysicalMemory";
        const double bytesPerGigabyte = 1_073_741_824.0;
        var usableGigabytes = status.ullTotalPhys / bytesPerGigabyte;
        var detail = $"{(status.ullTotalPhys - status.ullAvailPhys) / bytesPerGigabyte:0.0} GB in use of {usableGigabytes:0.0} GB usable (a little less than is fitted).";
        return PerformanceRules.JudgeMemory(status.dwMemoryLoad, usableGigabytes) with
        {
            TechCommand = techCommand,
            TechDetail = detail,
            Tables = includeBiggestPrograms ? PerformanceRules.BuildMemoryTables(ReadProcessMemory()) : [],
        };
    }

    private static List<ProcessMemoryUse> ReadProcessMemory()
    {
        var ownProcessId = Environment.ProcessId;
        var usage = new List<ProcessMemoryUse>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == ownProcessId || IsSystemProcess(process.ProcessName)) continue;
                try { usage.Add(new ProcessMemoryUse(process.ProcessName, process.WorkingSet64)); }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException) { /* protected or already exited: skip */ }
            }
        }
        return usage;
    }

    /// <summary>
    /// How busy each drive was over a second, the way Task Manager's "Active time" works (100 minus the time the drive sat
    /// idle). Each drive is read on its own, because the total across several drives hides one that is pinned. Blocks while
    /// it samples, so only call from a background thread.
    /// </summary>
    public static CheckResult CheckDiskActivity()
    {
        const string techCommand = "Get-Counter '\\PhysicalDisk(*)\\% Idle Time'";
        var counters = new List<(string Name, PerformanceCounter Counter)>();
        try
        {
            var driveNames = new PerformanceCounterCategory("PhysicalDisk").GetInstanceNames().Where(name => name != "_Total");
            counters.AddRange(driveNames.Select(name => (name, new PerformanceCounter("PhysicalDisk", "% Idle Time", name))));

            foreach (var (_, counter) in counters) counter.NextValue(); // the first read is always 0: it only sets the baseline
            Thread.Sleep(DiskSampleMilliseconds);
            var disks = counters.Select(entry => new DiskActivity(entry.Name, Math.Clamp(100 - entry.Counter.NextValue(), 0, 100))).ToList();

            var detail = disks.Count == 0
                ? "Windows listed no drives to sample."
                : $"Busy time over {DiskSampleMilliseconds} ms: {string.Join("; ", disks.Select(disk => $"{disk.Name} {disk.ActivePercent:0.0}%"))}.";
            return PerformanceRules.JudgeDiskActivity(disks) with { TechCommand = techCommand, TechDetail = detail };
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or Win32Exception)
        {
            return new CheckResult(CheckStatus.Warn, "Couldn't read disk activity on this system.", techCommand, CheckText.DescribeException(exception));
        }
        finally
        {
            foreach (var (_, counter) in counters) counter.Dispose();
        }
    }

    /// <summary>Asks what kind of drive Windows itself is installed on.</summary>
    public static CheckResult CheckSystemDriveType()
    {
        const string techCommand = "Get-Partition -DriveLetter C | Get-Disk | Get-PhysicalDisk | Select FriendlyName,MediaType";
        var systemDrive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
        var inventory = EnvironmentInfoService.GatherDriveInventory();
        var detail = $"System drive {systemDrive}. " + (inventory.Count == 0
            ? "No drives were listed."
            : string.Join("; ", inventory.Select(entry => $"{entry.FriendlyName} ({entry.MediaType}) holds {(entry.DriveLetters.Count == 0 ? "no drive letters" : string.Join(" ", entry.DriveLetters))}")));
        return PerformanceRules.JudgeSystemDrive(systemDrive, inventory) with
        {
            TechCommand = techCommand,
            TechDetail = detail,
            Tables = PerformanceRules.BuildPhysicalDrivesTables(systemDrive, inventory),
        };
    }

    /// <summary>Leftover files under Windows Update's download cache - a common cause of stuck
    /// updates. Read-only (just sums file sizes); the matching fix would need to stop the
    /// Windows Update service before clearing the folder, not wired yet.</summary>
    public static CheckResult CheckStuckUpdateFiles()
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download");
            if (!Directory.Exists(path))
                return new CheckResult(CheckStatus.Pass, "No leftover update files found.", "Get-ChildItem C:\\Windows\\SoftwareDistribution\\Download", "The download folder doesn't exist.");

            var sizeInGigabytes = new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length) / 1_073_741_824.0;

            const string techCommand = "Get-ChildItem C:\\Windows\\SoftwareDistribution\\Download -Recurse | Measure-Object Length -Sum";
            var detail = $"{path}: {sizeInGigabytes:0.00} GB.";
            return sizeInGigabytes switch
            {
                < 1 => new CheckResult(CheckStatus.Pass, "No significant leftover update files found.", techCommand, detail),
                < 3 => new CheckResult(CheckStatus.Warn, $"{sizeInGigabytes:0.#} GB of leftover update files found - may be worth clearing.", techCommand, detail),
                _ => new CheckResult(CheckStatus.Bad, $"{sizeInGigabytes:0.#} GB of leftover update files found - likely causing issues.", techCommand, detail),
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.Warn, "Couldn't check for leftover update files.", "Get-ChildItem C:\\Windows\\SoftwareDistribution\\Download", CheckText.DescribeException(exception));
        }
    }

    public static CheckResult CheckTimeSinceRestart()
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        return PerformanceRules.JudgeTimeSinceRestart(uptime) with
        {
            TechCommand = "(Get-Date) - (Get-CimInstance Win32_OperatingSystem).LastBootUpTime",
            TechDetail = $"Uptime {(int)uptime.TotalDays}d {uptime.Hours}h {uptime.Minutes}m since the last full start.",
        };
    }

    public static CheckResult CheckFreeDiskSpace()
    {
        var fixedDrives = DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady).ToList();
        if (fixedDrives.Count == 0)
            return new CheckResult(CheckStatus.Warn, "No fixed drives were found to check.");

        const string techCommand = "Get-Volume | Select DriveLetter,Size,SizeRemaining";
        const double bytesPerGigabyte = 1_073_741_824.0;
        var drives = fixedDrives.Select(drive => new DriveSpace(drive.Name, drive.AvailableFreeSpace / bytesPerGigabyte, drive.TotalSize / bytesPerGigabyte)).ToList();
        var detail = string.Join("; ", drives.Select(drive => $"{drive.Name} {drive.FreeGigabytes:0.0} of {drive.TotalGigabytes:0.0} GB free"));
        return DriveRules.JudgeFreeSpace(drives) with { TechCommand = techCommand, TechDetail = detail, Tables = DriveRules.BuildSpaceTables(drives) };
    }

    private const string CurrentVersionKey = @"Software\Microsoft\Windows\CurrentVersion";

    /// <summary>
    /// Counts what Windows starts by itself and that Task Manager's Startup apps list has switched on: the Run keys for this
    /// user, all users and 32-bit programs, and both Startup folders.
    /// </summary>
    public static CheckResult CheckStartupPrograms()
    {
        const string techCommand = "Get-CimInstance Win32_StartupCommand | Select Name,Command,Location";
        var entries = ReadStartupEntries();
        return StartupRules.Judge(entries) with { TechCommand = techCommand, TechDetail = StartupRules.Describe(entries), Tables = StartupRules.BuildTables(entries) };
    }

    private static List<StartupEntry> ReadStartupEntries()
    {
        List<StartupEntry> entries = [];
        entries.AddRange(ReadRunKey(NativeRegistry.CurrentUser, CurrentVersionKey + @"\Run", "Run", StartupSource.CurrentUserRun));
        entries.AddRange(ReadRunKey(NativeRegistry.LocalMachine, CurrentVersionKey + @"\Run", "Run", StartupSource.AllUsersRun));
        entries.AddRange(ReadRunKey(NativeRegistry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", StartupSource.AllUsersRun32Bit));
        entries.AddRange(ReadStartupFolder(Environment.SpecialFolder.Startup, NativeRegistry.CurrentUser, StartupSource.CurrentUserFolder));
        entries.AddRange(ReadStartupFolder(Environment.SpecialFolder.CommonStartup, NativeRegistry.LocalMachine, StartupSource.AllUsersFolder));
        return entries;
    }

    private static IEnumerable<StartupEntry> ReadRunKey(RegistryKey root, string keyPath, string approvalName, StartupSource source)
    {
        try
        {
            using var key = root.OpenSubKey(keyPath);
            using var approvals = root.OpenSubKey(CurrentVersionKey + @"\Explorer\StartupApproved\" + approvalName);
            return (key?.GetValueNames() ?? [])
                .Where(name => name.Length > 0) // the unnamed "(Default)" value isn't a program
                .Select(name => new StartupEntry(name, source, StartupRules.IsDisabledByUser(approvals?.GetValue(name) as byte[])))
                .ToList();
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return []; // a list that can't be read adds nothing, rather than a made-up number
        }
    }

    private static IEnumerable<StartupEntry> ReadStartupFolder(Environment.SpecialFolder folder, RegistryKey approvalRoot, StartupSource source)
    {
        try
        {
            var path = Environment.GetFolderPath(folder);
            if (!Directory.Exists(path)) return [];

            using var approvals = approvalRoot.OpenSubKey(CurrentVersionKey + @"\Explorer\StartupApproved\StartupFolder");
            return Directory.GetFiles(path)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(StartupRules.IsStartupFile)
                .Select(fileName => new StartupEntry(Path.GetFileNameWithoutExtension(fileName), source, StartupRules.IsDisabledByUser(approvals?.GetValue(fileName) as byte[])))
                .ToList();
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    /// <summary>Names the program using the most processor over a second, and lists the busiest few for the report. Blocks while it samples, so only call from a background thread.</summary>
    public static CheckResult CheckTopCpuConsumer()
    {
        const string techCommand = "Get-Process | Sort-Object CPU -Descending | Select -First 5 Name,CPU";
        var before = SnapshotProcessorTimes();
        var clock = Stopwatch.StartNew();
        Thread.Sleep(CpuSampleMilliseconds);
        var usage = MeasureProcessCpu(before, clock);

        var busiest = usage
            .GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProcessCpuUse(group.Key, group.Sum(entry => entry.CpuPercent)))
            .OrderByDescending(program => program.CpuPercent)
            .Take(5)
            .ToList();
        var detail = busiest.Count == 0 ? "No process CPU times could be read." : string.Join("; ", busiest.Select(program => $"{program.Name} {program.CpuPercent:0.0}%"));

        return PerformanceRules.JudgeTopCpuConsumer(usage) with
        {
            TechCommand = techCommand,
            TechDetail = detail,
            Tables = PerformanceRules.BuildBusiestProgramsTables(usage),
        };
    }

    private static bool IsSystemProcess(string name) => ProcessRules.IsKernelProcess(name);

    /// <summary>
    /// SafeAutoFix - deletes files and folders under the OS-designated temp directory
    /// (<see cref="Path.GetTempPath"/>). Individual locked/in-use items are skipped rather than
    /// failing the whole operation - some in-use temp files is normal, not an error. Matches
    /// the brief's "temp cleanup" whitelist entry; no undo needed, temp files are disposable
    /// by definition.
    /// </summary>
    public static Task<bool> CleanTempFilesAsync() => Task.Run(() =>
    {
        var tempPath = Path.GetTempPath();

        foreach (var file in SafeEnumerate(() => Directory.EnumerateFiles(tempPath)))
        {
            try { File.Delete(file); }
            catch { /* in use or access denied - skip, not a failure */ }
        }

        foreach (var dir in SafeEnumerate(() => Directory.EnumerateDirectories(tempPath)))
        {
            try { Directory.Delete(dir, recursive: true); }
            catch { /* not empty/in use - skip, not a failure */ }
        }

        return true;
    });

    private static List<string> SafeEnumerate(Func<IEnumerable<string>> enumerate)
    {
        try { return enumerate().ToList(); }
        catch { return new List<string>(); }
    }
}
