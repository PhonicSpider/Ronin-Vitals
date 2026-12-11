using System.Text.RegularExpressions;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>A runtime library programs rely on, such as the Visual C++ runtime or .NET, and the version installed.</summary>
public sealed record RuntimeLibrary(string Family, string Name, string Version);

/// <summary>
/// Judges whether the runtime libraries most programs and games need are installed. A program that needs one that is missing
/// fails to start or crashes at launch. Pure, so it can be tested with sample lists.
/// </summary>
public static partial class RuntimeRules
{
    public const string VisualCppFamily = "Visual C++";
    public const string DotNetFrameworkFamily = ".NET Framework";
    public const string DotNetFamily = ".NET";
    public const string VisualCpp64Bit = "Visual C++ 2015-2022 (64-bit)";
    public const string VisualCpp32Bit = "Visual C++ 2015-2022 (32-bit)";

    /// <summary>Microsoft's release numbers for each .NET Framework 4.x version. The number found is the version if it is at least this high.</summary>
    private static readonly (int Release, string Version)[] DotNetFrameworkVersions =
    [
        (533320, "4.8.1"), (528040, "4.8"), (461808, "4.7.2"), (461308, "4.7.1"), (460798, "4.7"),
        (394802, "4.6.2"), (394254, "4.6.1"), (393295, "4.6"), (379893, "4.5.2"), (378675, "4.5.1"), (378389, "4.5"),
    ];

    /// <summary>The .NET Framework 4.x version for the release number Windows stores, or null for one older than 4.5.</summary>
    public static string? NameDotNetFramework(int release) =>
        DotNetFrameworkVersions.FirstOrDefault(entry => release >= entry.Release).Version;

    /// <summary>The older Visual C++ redistributables (2005 to 2013) by name. Their helper components aren't counted.</summary>
    public static bool IsOlderVisualCppRedistributable(string displayName) =>
        OlderVisualCppPattern().IsMatch(displayName) && !displayName.Contains("Additional Runtime", StringComparison.OrdinalIgnoreCase)
        && !displayName.Contains("Minimum Runtime", StringComparison.OrdinalIgnoreCase);

    /// <summary>"v14.44.35211.00" shown as "14.44.35211.00".</summary>
    public static string CleanVersion(string version) => version.TrimStart('v', 'V');

    public static CheckResult Judge(IReadOnlyList<RuntimeLibrary> libraries, bool is64BitWindows)
    {
        var required = is64BitWindows ? new[] { VisualCpp64Bit, VisualCpp32Bit } : [VisualCpp32Bit];
        var missing = required.Where(name => !libraries.Any(library => library.Name == name)).ToList();

        if (missing.Count > 0)
        {
            var versions = string.Join(" and ", missing.Select(name => name == VisualCpp64Bit ? "64-bit" : "32-bit"));
            return new CheckResult(CheckStatus.Warn,
                $"The Visual C++ runtime that most programs and games need isn't installed ({versions}). A program that needs it won't start or crashes as it opens.");
        }

        var visualCpp = libraries.Where(library => library.Name == VisualCpp64Bit || (!is64BitWindows && library.Name == VisualCpp32Bit)).Select(library => library.Version).FirstOrDefault();
        var framework = libraries.FirstOrDefault(library => library.Family == DotNetFrameworkFamily)?.Version;
        var frameworkText = framework is null ? string.Empty : $" and .NET Framework {framework}";
        return new CheckResult(CheckStatus.Pass, $"The runtime libraries most programs rely on are installed: Visual C++ 2015-2022 ({visualCpp ?? "installed"}){frameworkText}.");
    }

    public static string Describe(IReadOnlyList<RuntimeLibrary> libraries) =>
        libraries.Count == 0
            ? "No runtime libraries were found."
            : string.Join("; ", libraries.Select(library => $"{library.Name} {library.Version}"));

    /// <summary>Every runtime found, grouped as Visual C++ first and then .NET, with the version of each.</summary>
    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<RuntimeLibrary> libraries)
    {
        if (libraries.Count == 0) return [];

        var rows = libraries
            .OrderBy(library => FamilyOrder(library.Family))
            .ThenBy(library => library.Name, StringComparer.OrdinalIgnoreCase)
            .Select(library => new ReportRow([library.Family, library.Name, library.Version]))
            .ToList();

        return [new ReportTable("Runtime libraries installed", ["Family", "Name", "Version"], rows,
            Note: "Programs and games are built against these and need them installed. Several versions side by side is normal: each program uses the one it was made for.",
            StartsCollapsed: rows.Count > 12)];
    }

    private static int FamilyOrder(string family) => family switch
    {
        VisualCppFamily => 0,
        DotNetFrameworkFamily => 1,
        _ => 2,
    };

    [GeneratedRegex(@"^Microsoft Visual C\+\+ (2005|2008|2010|2012|2013)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OlderVisualCppPattern();
}
