using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// One Application Error (crash) or Application Hang (freeze) from the event log. <paramref name="ExceptionCode"/> is Windows'
/// error code for a crash, such as c0000005 (empty for a freeze).
/// </summary>
public sealed record CrashEvent(string Program, string FaultingModule, bool WasFreeze, DateTime? Time = null, string ExceptionCode = "");

/// <summary>Turns a week of crash events into one plain-language result. Pure, so it can be tested without an event log.</summary>
public static class CrashRules
{
    public const int WindowDays = 7;
    public const int ShellWindowDays = 30;
    public const int RepeatedCrashCount = 3;
    private const int TableRowLimit = 15;

    /// <summary>What an exception code means for the person looking at it. A few are worth acting on; the rest only explain.</summary>
    private static readonly Dictionary<string, (string Meaning, bool IsActionable)> ExceptionCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["c0000005"] = ("The program used memory it shouldn't have. A bug in the program, a driver or faulty memory can cause it.", false),
        ["c0000006"] = ("Windows couldn't read part of the program from the drive. A failing drive or a damaged file can cause it.", true),
        ["c0000017"] = ("The PC ran out of memory.", true),
        ["c000001d"] = ("The program asked the processor to do something it can't. It may be the wrong build of the program, or an unstable processor.", true),
        ["c0000094"] = ("The program divided by zero, a bug in the program.", false),
        ["c00000fd"] = ("The program ran out of working space, a bug in the program.", false),
        ["c0000135"] = ("A file the program needs wasn't found. A missing runtime library or a damaged install is the usual cause.", true),
        ["c0000142"] = ("A file the program needs wouldn't start. A damaged install or a missing runtime library is the usual cause.", true),
        ["c000007b"] = ("The program loaded the wrong kind of file, such as a 32-bit file where a 64-bit one was needed. A missing or wrong runtime library is the usual cause.", true),
        ["c0000374"] = ("Windows found the program's memory had been damaged. A bug, a driver or faulty memory can cause it.", false),
        ["c0000409"] = ("The program stopped itself after a safety check failed, usually a bug or a damaged file.", false),
        ["e0434352"] = ("A program written for .NET hit an error it didn't handle.", false),
        ["e06d7363"] = ("The program hit an error it didn't handle.", false),
    };

    /// <summary>The programs that make up Windows' own desktop, Start menu, search and Settings, with what each one does. When these crash, Windows itself acts oddly.</summary>
    private static readonly Dictionary<string, string> WindowsShellPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["explorer.exe"] = "the desktop, taskbar and File Explorer",
        ["SystemSettings.exe"] = "the Settings app",
        ["ShellExperienceHost.exe"] = "the taskbar flyouts, clock and notifications",
        ["StartMenuExperienceHost.exe"] = "the Start menu",
        ["SearchHost.exe"] = "Windows search",
        ["SearchApp.exe"] = "Windows search",
        ["sihost.exe"] = "the part of Windows that runs notifications and menus",
        ["TextInputHost.exe"] = "the on-screen keyboard and emoji panel",
        ["ctfmon.exe"] = "the text input service for keyboard languages and handwriting",
        ["dwm.exe"] = "the part of Windows that draws every window",
        ["ApplicationFrameHost.exe"] = "the frame around Store apps",
        ["LockApp.exe"] = "the lock screen",
        ["ShellHost.exe"] = "part of the Windows 11 desktop",
    };

    public static CheckResult Summarize(IReadOnlyList<CrashEvent> events)
    {
        if (events.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"No programs crashed or froze in the last {WindowDays} days.");

        var byProgram = GroupByProgram(events);
        var worst = byProgram[0];
        var worstCount = worst.Count();
        var verb = worst.All(crash => crash.WasFreeze) ? "froze" : worst.Any(crash => crash.WasFreeze) ? "crashed or froze" : "crashed";
        var others = byProgram.Count - 1;
        var othersText = others == 0 ? "" : $" {others} other {CheckText.Plural(others, "program", "programs")} also had problems.";
        var cause = DescribeLikelyCause(worst.Select(crash => crash.FaultingModule));
        if (cause.Length == 0) cause = DescribeActionableCode(worst.Select(crash => crash.ExceptionCode));

        var text = $"{worst.Key} {verb} {worstCount} {CheckText.Plural(worstCount, "time", "times")} in the last {WindowDays} days.{cause}{othersText}";
        var status = worstCount >= RepeatedCrashCount ? CheckStatus.Bad : CheckStatus.Warn;
        return new CheckResult(status, text);
    }

    /// <summary>Whether this program is part of Windows' own desktop, Start menu, search or Settings.</summary>
    public static bool IsWindowsShellProgram(string program) => WindowsShellPrograms.ContainsKey(program);

    /// <summary>Crashes and freezes of Windows' own desktop and Settings programs, which make Windows act oddly.</summary>
    public static CheckResult SummarizeWindowsShell(IReadOnlyList<CrashEvent> shellEvents)
    {
        if (shellEvents.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"Windows' own desktop, Start menu and Settings programs haven't crashed or frozen in the last {ShellWindowDays} days.");

        var worst = GroupByProgram(shellEvents)[0];
        var count = worst.Count();
        var purpose = WindowsShellPrograms.GetValueOrDefault(worst.Key, "part of Windows' own desktop");
        var text = $"{worst.Key} ({purpose}) crashed or froze {count} {CheckText.Plural(count, "time", "times")} in the last {ShellWindowDays} days. That can make Windows act oddly.";
        return new CheckResult(count >= RepeatedCrashCount ? CheckStatus.Bad : CheckStatus.Warn, text);
    }

    /// <summary>One line per program, most crashes first, with the module that most often failed.</summary>
    public static string DescribeEvents(IReadOnlyList<CrashEvent> events) =>
        events.Count == 0
            ? $"No Application Error (1000) or Application Hang (1002) events in the last {WindowDays} days."
            : string.Join("; ", GroupByProgram(events)
                .Take(5)
                .Select(group => $"{group.Key} x{group.Count()} (module {MostCommon(group.Select(crash => crash.FaultingModule))}, code {MostCommon(group.Select(crash => crash.ExceptionCode))})"));

    /// <summary>Each program that crashed or froze with how often, the file that failed, Windows' error code and when it last happened.</summary>
    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<CrashEvent> events, int days = WindowDays)
    {
        if (events.Count == 0) return [];

        var rows = GroupByProgram(events)
            .Take(TableRowLimit)
            .Select(group =>
            {
                var code = MostCommon(group.Select(crash => crash.ExceptionCode));
                var latest = group.Where(crash => crash.Time.HasValue).Select(crash => crash.Time!.Value).DefaultIfEmpty().Max();
                return new ReportRow(
                    [
                        group.Key,
                        group.Count(crash => !crash.WasFreeze).ToString(CultureInfo.InvariantCulture),
                        group.Count(crash => crash.WasFreeze).ToString(CultureInfo.InvariantCulture),
                        MostCommon(group.Select(crash => crash.FaultingModule)),
                        DescribeCode(code),
                        latest == default ? "Not recorded" : latest.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture),
                    ],
                    group.Count() >= RepeatedCrashCount ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
            })
            .ToList();

        return [new ReportTable($"Programs that crashed or froze in the last {days} days", ["Program", "Crashes", "Freezes", "File that failed", "What the error means", "Last happened"], rows,
            Note: "The file that failed is where the crash happened, which isn't always the file at fault. A graphics driver file points at the driver. A Windows file such as KERNELBASE.dll usually means the program itself hit an error.")];
    }

    /// <summary>The error code in words, or the bare code when Vitals doesn't know it.</summary>
    public static string DescribeCode(string exceptionCode)
    {
        if (string.IsNullOrWhiteSpace(exceptionCode) || exceptionCode == "unknown") return "Not recorded";
        return ExceptionCodes.TryGetValue(exceptionCode, out var known) ? $"{known.Meaning} ({exceptionCode})" : $"Error code {exceptionCode}";
    }

    /// <summary>A sentence for an error code that points at something the person can act on, such as a missing runtime library.</summary>
    internal static string DescribeActionableCode(IEnumerable<string> exceptionCodes)
    {
        var code = MostCommon(exceptionCodes);
        return ExceptionCodes.TryGetValue(code, out var known) && known.IsActionable ? $" {known.Meaning}" : string.Empty;
    }

    /// <summary>A graphics driver file in the crash is worth naming: it points at the driver, not the program.</summary>
    internal static string DescribeLikelyCause(IEnumerable<string> faultingModules)
    {
        var module = MostCommon(faultingModules).ToLowerInvariant();
        string[] graphicsPrefixes = ["nvlddmkm", "nvwgf2um", "nvd3dum", "nvoglv", "atidxx", "atiumd", "amdxx", "amdvlk", "igd", "ig9icd", "igxel", "d3d11", "d3d12", "dxgi"];
        return graphicsPrefixes.Any(module.StartsWith)
            ? " The crash points at a graphics driver file, so updating the graphics driver may help."
            : "";
    }

    private static List<IGrouping<string, CrashEvent>> GroupByProgram(IReadOnlyList<CrashEvent> events) =>
        events
            .GroupBy(crash => crash.Program, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string MostCommon(IEnumerable<string> values) =>
        values.Where(value => !string.IsNullOrWhiteSpace(value) && !value.Equals("unknown", StringComparison.OrdinalIgnoreCase))
              .GroupBy(value => value, StringComparer.OrdinalIgnoreCase)
              .OrderByDescending(group => group.Count())
              .Select(group => group.Key)
              .FirstOrDefault() ?? "unknown";
}
