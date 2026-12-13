using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>Read-only checks of what running programs are doing to memory and responsiveness.</summary>
public static class ProcessDiagnosticsService
{
    private const int TopProgramsShown = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotalPages;
        public nuint CommitLimitPages;
        public nuint CommitPeakPages;
        public nuint PhysicalTotalPages;
        public nuint PhysicalAvailablePages;
        public nuint SystemCachePages;
        public nuint KernelTotalPages;
        public nuint KernelPagedPages;
        public nuint KernelNonpagedPages;
        public nuint PageSizeBytes;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPerformanceInfo(out PerformanceInformation information, uint size);

    public static CheckResult CheckTopMemoryConsumer()
    {
        const string techCommand = "Get-Process | Group-Object Name | Select Name,@{n='MB';e={($_.Group | Measure-Object WorkingSet64 -Sum).Sum/1MB}} | Sort-Object MB -Descending";
        var usage = new List<(string Name, long WorkingSetBytes)>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try { usage.Add((process.ProcessName, process.WorkingSet64)); }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException) { /* protected or just exited */ }
            }
        }

        var ranked = ProcessRules.GroupByProgram(usage);
        var detail = string.Join("; ", ranked.Take(TopProgramsShown).Select(group => $"{group.Name}: {group.WorkingSetBytes / 1_048_576} MB ({group.InstanceCount})"));
        var totalPhysicalBytes = SystemDiagnosticsService.ReadTotalPhysicalBytes() is > 0 and var installedBytes ? installedBytes : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return ProcessRules.JudgeMemoryUse(ranked, totalPhysicalBytes) with
        {
            TechCommand = techCommand,
            TechDetail = detail,
            Tables = ProcessRules.BuildMemoryTables(ranked, totalPhysicalBytes),
        };
    }

    public static CheckResult CheckNotResponding()
    {
        const string techCommand = "Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and -not $_.Responding } | Select Name,Id";
        var frozen = new List<string>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != IntPtr.Zero && !process.Responding) frozen.Add(process.ProcessName);
                }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException) { /* protected or just exited */ }
            }
        }

        var programs = frozen.Distinct().ToList();
        var detail = frozen.Count == 0 ? "All windowed processes answered." : string.Join(", ", frozen);
        return ProcessRules.JudgeNotResponding(programs) with { TechCommand = techCommand, TechDetail = detail, Tables = ProcessRules.BuildNotRespondingTables(programs) };
    }

    /// <summary>The process holding the most handles (open files, windows and the like). A program that never lets go of them is leaking.</summary>
    public static CheckResult CheckHandleUse()
    {
        const string techCommand = "Get-Process | Sort-Object HandleCount -Descending | Select -First 5 Name,HandleCount,@{n='Threads';e={$_.Threads.Count}}";
        var processes = new List<ProcessHandleUse>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (ProcessRules.IsKernelProcess(process.ProcessName)) continue;
                try { processes.Add(new ProcessHandleUse(process.ProcessName, process.HandleCount, process.Threads.Count)); }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException) { /* protected or just exited */ }
            }
        }

        var detail = string.Join("; ", processes.OrderByDescending(process => process.Handles).Take(TopProgramsShown).Select(process => $"{process.Name} {process.Handles} handles, {process.Threads} threads"));
        return ProcessRules.JudgeHandles(processes) with { TechCommand = techCommand, TechDetail = detail, Tables = ProcessRules.BuildHandleTables(processes) };
    }

    /// <summary>How much memory Windows has promised out against its limit, its page file, and the memory its drivers hold.</summary>
    public static CheckResult CheckMemoryCommitment()
    {
        const string techCommand = "Get-Counter '\\Memory\\Committed Bytes','\\Memory\\Commit Limit','\\Memory\\Pool Nonpaged Bytes','\\Memory\\Pool Paged Bytes'";
        if (!GetPerformanceInfo(out var information, (uint)Marshal.SizeOf<PerformanceInformation>()))
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read how much memory Windows has promised out.", techCommand, $"GetPerformanceInfo failed (error {Marshal.GetLastWin32Error()}).");

        var commitment = ToCommitment(information);
        return CommitRules.Judge(commitment) with { TechCommand = techCommand, TechDetail = CommitRules.Describe(commitment), Tables = CommitRules.BuildTables(commitment) };
    }

    private static MemoryCommitment ToCommitment(PerformanceInformation information)
    {
        var pageBytes = (long)information.PageSizeBytes;
        return new MemoryCommitment(
            CommittedBytes: (long)information.CommitTotalPages * pageBytes,
            CommitLimitBytes: (long)information.CommitLimitPages * pageBytes,
            CommitPeakBytes: (long)information.CommitPeakPages * pageBytes,
            PhysicalBytes: (long)information.PhysicalTotalPages * pageBytes,
            NonpagedPoolBytes: (long)information.KernelNonpagedPages * pageBytes,
            PagedPoolBytes: (long)information.KernelPagedPages * pageBytes,
            FileCacheBytes: (long)information.SystemCachePages * pageBytes,
            Handles: (int)information.HandleCount,
            Processes: (int)information.ProcessCount,
            Threads: (int)information.ThreadCount);
    }
}
