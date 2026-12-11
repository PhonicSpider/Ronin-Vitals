using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>A program on this PC known for changing Windows settings, services or the registry on its own.</summary>
internal sealed record TweakTool(string ProgramName, string Publisher, string WhatItChanges);

/// <summary>
/// Spots clean-up, optimiser and privacy tools. They change settings, policies and services, and the changes outlast the tool,
/// so a setting that "won't stay changed" is often one of theirs. Pure, so it can be tested with sample program lists.
/// </summary>
internal static class TweakToolRules
{
    private sealed record KnownTool(string NamePattern, string WhatItChanges);

    private static readonly KnownTool[] KnownTools =
    [
        new("CCleaner", "Clears caches and can switch off start-up programs and tasks."),
        new("Advanced SystemCare", "Applies 'optimisations' to services, start-up and settings."),
        new("IObit", "Applies 'optimisations' to services, start-up and settings."),
        new("Driver Booster", "Installs drivers on its own, which can replace a working one."),
        new("Wise Care", "Cleans the registry and changes performance settings."),
        new("Wise Registry Cleaner", "Removes registry entries it judges unused."),
        new("Glary Utilities", "Cleans the registry and changes start-up and services."),
        new("TuneUp", "Applies 'optimisations' to services, start-up and settings."),
        new("Avast Cleanup", "Switches off programs and settings it calls unneeded."),
        new("WinOptimizer", "Applies 'optimisations' to services, start-up and settings."),
        new("Norton Utilities", "Cleans the registry and changes performance settings."),
        new("O&O ShutUp10", "Switches off Windows privacy and telemetry settings through policies."),
        new("ShutUp10", "Switches off Windows privacy and telemetry settings through policies."),
        new("Winaero Tweaker", "Changes hidden Windows settings through the registry."),
        new("DoNotSpy", "Switches off Windows privacy and telemetry settings."),
        new("Destroy Windows 10 Spying", "Switches off telemetry, services and tasks."),
        new("Win10 Privacy", "Switches off Windows privacy and telemetry settings."),
        new("Tweaking.com", "Repairs and changes Windows settings."),
        new("Process Lasso", "Changes how Windows shares the processor between programs."),
        new("Razer Cortex", "Stops background programs and services while gaming."),
        new("Privatezilla", "Switches off Windows privacy and telemetry settings."),
        new("Debloat", "Removes built-in Windows apps and switches off settings."),
    ];

    public static IReadOnlyList<TweakTool> Find(IReadOnlyList<InstalledProgram> programs)
    {
        var found = new List<TweakTool>();
        foreach (var program in programs)
        {
            var known = KnownTools.FirstOrDefault(tool => program.Name.Contains(tool.NamePattern, StringComparison.OrdinalIgnoreCase));
            if (known is not null)
                found.Add(new TweakTool(program.Name, program.Publisher ?? string.Empty, known.WhatItChanges));
        }

        return found.GroupBy(tool => tool.ProgramName, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).OrderBy(tool => tool.ProgramName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static CheckResult Judge(IReadOnlyList<TweakTool> tools)
    {
        if (tools.Count == 0)
            return new CheckResult(CheckStatus.Pass, "No clean-up, optimiser or privacy tools that change Windows settings were found.");

        var names = CheckText.Examples(tools.Select(tool => tool.ProgramName), 3);
        return new CheckResult(CheckStatus.Warn,
            $"{names} {CheckText.Plural(tools.Count, "is", "are")} installed. Tools like {CheckText.Plural(tools.Count, "this", "these")} change Windows settings, policies and services, and the changes stay after the tool is closed. " +
            "A setting that won't stay changed may be one of theirs.");
    }

    public static string Describe(IReadOnlyList<TweakTool> tools) =>
        tools.Count == 0 ? "No known tweak tools in the installed programs list." : string.Join("; ", tools.Select(tool => tool.ProgramName));

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<TweakTool> tools)
    {
        if (tools.Count == 0) return [];

        var rows = tools.Select(tool => new ReportRow([tool.ProgramName, Fallback(tool.Publisher), tool.WhatItChanges], ReportRowEmphasis.Notable)).ToList();
        return [new ReportTable("Tools that change Windows settings", ["Program", "Publisher", "What it can change"], rows,
            Note: "Open the tool and use its undo or restore option, or use Windows' own settings pages to change a setting back.")];
    }

    private static string Fallback(string value) => string.IsNullOrWhiteSpace(value) ? "not listed" : value;
}
