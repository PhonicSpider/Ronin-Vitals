using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// How much memory Windows has promised out, against how much it can promise, plus the memory its own drivers hold. All sizes are bytes.
/// </summary>
public sealed record MemoryCommitment(
    long CommittedBytes,
    long CommitLimitBytes,
    long CommitPeakBytes,
    long PhysicalBytes,
    long NonpagedPoolBytes,
    long PagedPoolBytes,
    long FileCacheBytes,
    int Handles,
    int Processes,
    int Threads)
{
    /// <summary>The commit limit is the installed memory plus the page file, so what is left over is the page file's size.</summary>
    public long PageFileBytes => Math.Max(0, CommitLimitBytes - PhysicalBytes);

    public double CommitShare => CommitLimitBytes <= 0 ? 0 : (double)CommittedBytes / CommitLimitBytes;
}

/// <summary>
/// Judges Windows' total memory commitment, its page file and the memory its drivers hold. Programs fail when the commitment reaches the
/// limit even if the PC shows free memory, and a driver that leaks memory shows up as an oversized driver pool. Pure, so it can be tested with sample readings.
/// </summary>
public static class CommitRules
{
    public const double WarnCommitShare = 0.80;
    public const double BadCommitShare = 0.90;
    public const long LargeNonpagedPoolBytes = 2L * 1_073_741_824;
    private const long NoPageFileBytes = 256L * 1_048_576;
    private const double BytesPerGigabyte = 1_073_741_824.0;
    private const double BytesPerMegabyte = 1_048_576.0;

    public static CheckResult Judge(MemoryCommitment commitment)
    {
        var committed = FormatGigabytes(commitment.CommittedBytes);
        var limit = FormatGigabytes(commitment.CommitLimitBytes);
        var share = commitment.CommitShare.ToString("P0", CultureInfo.InvariantCulture);

        if (commitment.CommitShare >= BadCommitShare)
            return new CheckResult(CheckStatus.Bad, $"Windows has promised out {committed} of the {limit} it can ({share}). It is close to running out, and programs will fail or close without warning.");

        if (commitment.CommitShare >= WarnCommitShare)
            return new CheckResult(CheckStatus.Warn, $"Windows has promised out {committed} of the {limit} it can ({share}). That is getting full, and a program asking for more may fail.");

        if (commitment.NonpagedPoolBytes >= LargeNonpagedPoolBytes)
            return new CheckResult(CheckStatus.Warn,
                $"Windows' drivers are holding {FormatGigabytes(commitment.NonpagedPoolBytes)} of memory that can never be moved to the drive, which is unusually large. A driver is probably leaking memory, and a restart gives it back.");

        if (commitment.PageFileBytes < NoPageFileBytes)
            return new CheckResult(CheckStatus.Warn,
                "Windows has no page file, the space on the drive it spills to when memory fills. Without one, programs and games can crash when memory is high even if some is free, and Windows can't save details of a blue screen.");

        return new CheckResult(CheckStatus.Pass, $"Windows has promised out {committed} of the {limit} it can ({share}), and its drivers hold a normal amount of memory.");
    }

    public static string Describe(MemoryCommitment commitment) =>
        $"Committed {FormatGigabytes(commitment.CommittedBytes)} of {FormatGigabytes(commitment.CommitLimitBytes)} (peak {FormatGigabytes(commitment.CommitPeakBytes)}). " +
        $"Page file about {FormatGigabytes(commitment.PageFileBytes)}. Non-paged pool {FormatMegabytes(commitment.NonpagedPoolBytes)}, paged pool {FormatMegabytes(commitment.PagedPoolBytes)}. " +
        $"{commitment.Processes} processes, {commitment.Threads} threads, {commitment.Handles:N0} handles.";

    public static IReadOnlyList<ReportTable> BuildTables(MemoryCommitment commitment)
    {
        var rows = new List<ReportRow>
        {
            new(["Memory fitted", FormatGigabytes(commitment.PhysicalBytes)]),
            new(["Page file", commitment.PageFileBytes < NoPageFileBytes ? "None" : FormatGigabytes(commitment.PageFileBytes)],
                commitment.PageFileBytes < NoPageFileBytes ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
            new(["Most Windows can promise out", FormatGigabytes(commitment.CommitLimitBytes)]),
            new(["Promised out now", $"{FormatGigabytes(commitment.CommittedBytes)} ({commitment.CommitShare.ToString("P0", CultureInfo.InvariantCulture)})"],
                commitment.CommitShare >= WarnCommitShare ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
            new(["Highest since the last restart", FormatGigabytes(commitment.CommitPeakBytes)]),
            new(["Drivers' memory that can't leave RAM", FormatMegabytes(commitment.NonpagedPoolBytes)],
                commitment.NonpagedPoolBytes >= LargeNonpagedPoolBytes ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
            new(["Drivers' memory that can move to the drive", FormatMegabytes(commitment.PagedPoolBytes)]),
            new(["Recently used files kept in memory", FormatMegabytes(commitment.FileCacheBytes)], ReportRowEmphasis.Muted),
            new(["Programs running", commitment.Processes.ToString("N0", CultureInfo.InvariantCulture)]),
            new(["Threads running", commitment.Threads.ToString("N0", CultureInfo.InvariantCulture)]),
            new(["Handles open", commitment.Handles.ToString("N0", CultureInfo.InvariantCulture)]),
        };
        return [new ReportTable("Memory commitment and Windows' own memory", ["Measure", "Value"], rows,
            Note: "Promised out is memory Windows has agreed to give programs, whether or not they have used it yet. It can fill up while the memory shown in use still looks low.")];
    }

    private static string FormatGigabytes(long bytes) => $"{bytes / BytesPerGigabyte:0.0} GB";

    private static string FormatMegabytes(long bytes) =>
        bytes >= BytesPerGigabyte ? FormatGigabytes(bytes) : $"{bytes / BytesPerMegabyte:0} MB";
}
