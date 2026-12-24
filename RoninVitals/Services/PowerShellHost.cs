using System.IO;
using System.Text;

namespace RoninVitals.Services;

/// <summary>Why PowerShell can't be fully used. Each cause has its own advice.</summary>
internal enum PowerShellTrouble { None, Blocked, Restricted, Missing, Crashing }

/// <summary>What asking one PowerShell for its version and language mode showed.</summary>
internal sealed record PowerShellProbe(PowerShellTrouble Trouble, Version? Version);

/// <summary>The PowerShell that scripts run in: Windows PowerShell 5.1, or PowerShell 7 when 5.1 can't be used.</summary>
internal sealed record PowerShellHostChoice(bool IsWindowsPowerShell, Version? Version, PowerShellTrouble Trouble)
{
    public PowerShellTrouble WindowsPowerShellTrouble { get; init; }

    /// <summary>A restricted shell still runs some scripts, so it is tried.</summary>
    public bool CanRun => Trouble is PowerShellTrouble.None or PowerShellTrouble.Restricted;
}

/// <summary>What one script needs before it is worth running.</summary>
internal sealed record ScriptNeeds(int MinWindowsBuild = ScriptNeeds.OldestSupportedBuild, bool NeedsWindowsPowerShell = false)
{
    /// <summary>Windows 10 version 1607, the oldest Windows .NET 8 runs on.</summary>
    public const int OldestSupportedBuild = 14393;

    public static readonly ScriptNeeds Any = new();

    /// <summary>For the Store app commands, which PowerShell 7 can't load by itself.</summary>
    public static readonly ScriptNeeds WindowsPowerShellOnly = new(NeedsWindowsPowerShell: true);
}

internal static class PowerShellRules
{
    private static readonly Version Minimum = new(5, 1);

    public static PowerShellProbe Read(ToolResult result)
    {
        // Access denied, software restriction policy, and AppLocker or group policy.
        if (result.StartError is 5 or 786 or 1260 || result.Error.Contains("blocked by group policy", StringComparison.OrdinalIgnoreCase))
            return new PowerShellProbe(PowerShellTrouble.Blocked, null);
        if (result.StartError is 2 or 3) return new PowerShellProbe(PowerShellTrouble.Missing, null);

        var parts = result.Output.Split('\n')[^1].Trim().Split('|');
        if (!result.Succeeded || parts.Length != 2 || !System.Version.TryParse(parts[0], out var version) || version < Minimum)
            return new PowerShellProbe(PowerShellTrouble.Crashing, null);

        var full = parts[1].Equals("FullLanguage", StringComparison.OrdinalIgnoreCase);
        return new PowerShellProbe(full ? PowerShellTrouble.None : PowerShellTrouble.Restricted, version);
    }

    /// <param name="windows">What Windows PowerShell showed.</param>
    /// <param name="seven">Asks PowerShell 7, only when it might do better.</param>
    public static PowerShellHostChoice Choose(PowerShellProbe windows, Func<PowerShellProbe> seven)
    {
        var first = new PowerShellHostChoice(true, windows.Version, windows.Trouble) { WindowsPowerShellTrouble = windows.Trouble };
        if (windows.Trouble == PowerShellTrouble.None) return first;

        var other = seven();
        var second = first with { IsWindowsPowerShell = false, Version = other.Version, Trouble = other.Trouble };
        if (other.Trouble == PowerShellTrouble.None) return second;
        if (first.CanRun) return first;
        return second.CanRun ? second : first;
    }

    public static string Explain(PowerShellTrouble trouble) => trouble switch
    {
        PowerShellTrouble.Blocked => "Your organization's rules block PowerShell on this PC. Ask your IT department.",
        PowerShellTrouble.Restricted => "PowerShell is restricted on this PC (Constrained Language mode), which this needs more than. Ask your IT department.",
        PowerShellTrouble.Missing => "PowerShell is missing from this PC. To repair Windows, run sfc /scannow, then DISM /Online /Cleanup-Image /RestoreHealth.",
        PowerShellTrouble.Crashing => "PowerShell stops with an error on this PC. To repair Windows, run sfc /scannow, then DISM /Online /Cleanup-Image /RestoreHealth.",
        _ => string.Empty,
    };

    /// <summary>Why a script with these needs can't run here, or null when it can.</summary>
    public static string? Unmet(ScriptNeeds needs, PowerShellHostChoice host, int windowsBuild)
    {
        if (windowsBuild < needs.MinWindowsBuild) return $"This needs Windows build {needs.MinWindowsBuild} or later, and this PC has build {windowsBuild}.";
        if (!host.CanRun) return Explain(host.Trouble);
        if (needs.NeedsWindowsPowerShell && !host.IsWindowsPowerShell)
            return "This needs Windows PowerShell 5.1. " + Explain(host.WindowsPowerShellTrouble);
        return null;
    }
}

/// <summary>Finds, once, the PowerShell this PC can use.</summary>
internal static class PowerShellHost
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(30);

    private static readonly Lazy<PowerShellHostChoice> Found = new(() => PowerShellRules.Choose(Probe(WindowsPath), () => Probe(SevenPath)));

    public static PowerShellHostChoice Current => Found.Value;

    private static string WindowsPath => SystemTools.Resolve("powershell.exe");

    /// <summary>Under Program Files, which only administrators can change.</summary>
    public static string SevenPath => Path.Combine(
        Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "PowerShell", "7", "pwsh.exe");

    public static string ProgramPath => Current.IsWindowsPowerShell ? WindowsPath : SevenPath;

    private static PowerShellProbe Probe(string program)
    {
        // The answer is kept for the whole session, so leaving the card that asked first must not cut it short.
        using var uncancelled = CheckCancellation.Ignore();
        return PowerShellRules.Read(ProcessRunner.Run(program,
            ["-NoProfile", "-NonInteractive", "-Command", "\"$($PSVersionTable.PSVersion)|$($ExecutionContext.SessionState.LanguageMode)\""],
            ProbeTimeout, Encoding.UTF8));
    }
}

/// <summary>Lets a running check learn that PowerShell is why it came back empty.</summary>
internal static class PowerShellTroubleNote
{
    private static readonly AsyncLocal<List<string>?> Notes = new();

    /// <summary>Starts collecting for the check about to run.</summary>
    public static List<string> Begin() => Notes.Value = [];

    public static void Add(string reason) => Notes.Value?.Add(reason);
}
