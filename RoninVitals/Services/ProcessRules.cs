using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>All running instances of one program, added together (a browser alone can be dozens of processes).</summary>
public sealed record ProcessGroup(string Name, long WorkingSetBytes, int InstanceCount);

public static class ProcessRules
{
    public const double WarnShareOfMemory = 0.30;
    public const double BadShareOfMemory = 0.50;
    public const int WarnHandleCount = 20_000;
    public const int BadHandleCount = 60_000;
    private const double BytesPerGigabyte = 1_073_741_824.0;
    private const double BytesPerMegabyte = 1_048_576.0;
    private const int TableRowLimit = 12;
    private const int HandleTableRowLimit = 10;

    public static IReadOnlyList<ProcessGroup> GroupByProgram(IEnumerable<(string Name, long WorkingSetBytes)> processes) =>
        processes
            .GroupBy(process => process.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProcessGroup(group.Key, group.Sum(process => process.WorkingSetBytes), group.Count()))
            .OrderByDescending(group => group.WorkingSetBytes)
            .ToList();

    /// <summary>Judges the biggest memory user against the PC's total memory. <paramref name="ranked"/> must be biggest first.</summary>
    public static CheckResult JudgeMemoryUse(IReadOnlyList<ProcessGroup> ranked, long totalPhysicalBytes)
    {
        if (ranked.Count == 0 || totalPhysicalBytes <= 0)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't see which programs are using memory.");

        var top = ranked[0];
        var share = (double)top.WorkingSetBytes / totalPhysicalBytes;
        var gigabytes = top.WorkingSetBytes / BytesPerGigabyte;
        var copies = top.InstanceCount > 1 ? $" across {top.InstanceCount} processes" : "";
        var text = $"\"{top.Name}\" is using {gigabytes:0.0} GB of memory{copies} ({share:P0} of your RAM).";

        if (share >= BadShareOfMemory) return new CheckResult(CheckStatus.Bad, text);
        if (share >= WarnShareOfMemory) return new CheckResult(CheckStatus.Warn, text);
        return new CheckResult(CheckStatus.Pass, $"No single program is hogging memory. The biggest is \"{top.Name}\" at {gigabytes:0.0} GB{copies}.");
    }

    public static CheckResult JudgeNotResponding(IReadOnlyList<string> programNames) =>
        programNames.Count == 0
            ? new CheckResult(CheckStatus.Pass, "Every open program is responding.")
            : new CheckResult(CheckStatus.Warn, $"{CheckText.Examples(programNames)} {CheckText.Plural(programNames.Count, "has", "have")} stopped responding. Closing {CheckText.Plural(programNames.Count, "it", "them")} from Task Manager usually clears it.");

    /// <summary>The programs holding the most memory, each with its share of the PC's memory. <paramref name="ranked"/> must be biggest first.</summary>
    public static IReadOnlyList<ReportTable> BuildMemoryTables(IReadOnlyList<ProcessGroup> ranked, long totalPhysicalBytes)
    {
        if (ranked.Count == 0 || totalPhysicalBytes <= 0) return [];

        var rows = ranked
            .Take(TableRowLimit)
            .Select(group =>
            {
                var share = (double)group.WorkingSetBytes / totalPhysicalBytes;
                return new ReportRow(
                    [group.Name, PerformanceRules.DescribeProgram(group.Name), DescribeSize(group.WorkingSetBytes), share.ToString("P0", CultureInfo.InvariantCulture), group.InstanceCount.ToString(CultureInfo.InvariantCulture)],
                    share >= WarnShareOfMemory ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
            })
            .ToList();

        return [new ReportTable("Programs holding the most memory", ["Program", "What it is", "Memory in use", "Share of your memory", "Copies running"], rows,
            Note: "All copies of one program are added together, so a browser with many tabs shows as one line. Closing a program you aren't using gives its memory back.")];
    }

    /// <summary>The programs that have stopped responding, one row each.</summary>
    public static IReadOnlyList<ReportTable> BuildNotRespondingTables(IReadOnlyList<string> programNames)
    {
        if (programNames.Count == 0) return [];

        var rows = programNames
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => new ReportRow([name, PerformanceRules.DescribeProgram(name)], ReportRowEmphasis.Notable))
            .ToList();
        return [new ReportTable("Programs that stopped responding", ["Program", "What it is"], rows,
            Note: "A program is listed here when its window has stopped answering Windows. It may just be busy: give it a minute before closing it.")];
    }

    /// <summary>A program that has opened a huge number of handles (files, windows and the like) and never let go is leaking them, which slows the PC down.</summary>
    public static CheckResult JudgeHandles(IReadOnlyList<ProcessHandleUse> processes)
    {
        var worst = processes.OrderByDescending(process => process.Handles).FirstOrDefault();
        if (worst is null)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't see how many resources programs are holding.");

        var text = $"\"{worst.Name}\" is holding {worst.Handles:N0} handles (files, windows and other resources it has open).";
        if (worst.Handles >= BadHandleCount) return new CheckResult(CheckStatus.Bad, $"{text} That is far more than normal and usually means the program is leaking them. Restarting it frees them.");
        if (worst.Handles >= WarnHandleCount) return new CheckResult(CheckStatus.Warn, $"{text} That is more than normal and can mean the program is leaking them. Restarting it frees them.");
        return new CheckResult(CheckStatus.Pass, $"No program is holding an unusual number of resources. The most is \"{worst.Name}\" with {worst.Handles:N0} handles.");
    }

    /// <summary>The programs holding the most handles, one process each, because a leak is in one process, not across a program's copies.</summary>
    public static IReadOnlyList<ReportTable> BuildHandleTables(IReadOnlyList<ProcessHandleUse> processes)
    {
        if (processes.Count == 0) return [];

        var rows = processes
            .OrderByDescending(process => process.Handles)
            .Take(HandleTableRowLimit)
            .Select(process => new ReportRow(
                [process.Name, PerformanceRules.DescribeProgram(process.Name), process.Handles.ToString("N0", CultureInfo.InvariantCulture), process.Threads.ToString("N0", CultureInfo.InvariantCulture)],
                process.Handles >= WarnHandleCount ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable("Processes holding the most handles", ["Program", "What it is", "Handles held", "Threads"], rows,
            Note: $"A handle is one open file, window or other resource. Thousands are normal. A program that keeps opening them and never lets go climbs past {WarnHandleCount:N0}.")];
    }

    private static string DescribeSize(long bytes) =>
        bytes >= BytesPerGigabyte ? $"{bytes / BytesPerGigabyte:0.0} GB" : $"{bytes / BytesPerMegabyte:0} MB";

    /// <summary>Names the processes the handle check ignores because they are part of Windows' own kernel and can't be read.</summary>
    public static bool IsKernelProcess(string name) =>
        name is "Idle" or "System" or "Registry" or "Secure System" or "Memory Compression";
}

/// <summary>One running process and how many handles and threads it holds.</summary>
public sealed record ProcessHandleUse(string Name, int Handles, int Threads);
