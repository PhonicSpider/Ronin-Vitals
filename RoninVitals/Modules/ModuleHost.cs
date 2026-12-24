using System.Diagnostics;
using System.IO;

namespace RoninVitals.Modules;

/// <summary>Holds the modules found at startup so the rest of the app can read them without loading twice.</summary>
public static class ModuleHost
{
    private static IReadOnlyList<IFeatureModule> _discovered = [];

    /// <summary>The modules that loaded at startup. Empty when no module file is present.</summary>
    public static IReadOnlyList<IFeatureModule> Discovered => _discovered;

    /// <summary>A line for each add-on that was skipped, to show the person.</summary>
    public static IReadOnlyList<string> Problems { get; private set; } = [];

    private const string PluginsFolderName = "Plugins";

    /// <summary>
    /// Where add-ons are looked for. An installed copy has a <c>Plugins</c> folder above the app's own files; a single file also
    /// takes one beside itself.
    /// </summary>
    public static IReadOnlyList<string> FoldersFor(string? installedRoot, string programFolder) =>
        installedRoot is not null
            ? [Path.Combine(installedRoot, PluginsFolderName)]
            : [Path.Combine(programFolder, PluginsFolderName), programFolder];

    /// <summary>Loads the modules from the first folder that has the module file, and notes each one that was skipped.</summary>
    public static void Load(IReadOnlyList<string> folders)
    {
        var folder = folders.FirstOrDefault(candidate => File.Exists(Path.Combine(candidate, ModuleLoader.ModuleFileName)));
        if (folder is null) return;

        var result = ModuleLoader.LoadFromFolder(folder);
        foreach (var problem in result.Problems)
        {
            Trace.TraceWarning(problem);
        }
        _discovered = result.Modules;
        Problems = result.Problems;
    }
}
