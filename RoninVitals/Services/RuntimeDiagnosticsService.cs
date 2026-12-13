using System.IO;
using Microsoft.Win32;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>Read-only check that the runtime libraries programs are built against (Visual C++ and .NET) are installed.</summary>
public static class RuntimeDiagnosticsService
{
    private const string VisualCppRuntimeKey = @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes";
    private const string DotNetFrameworkKey = @"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full";

    public static CheckResult CheckRuntimeLibraries()
    {
        const string techCommand = "Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\VisualStudio\\14.0\\VC\\Runtimes\\*','HKLM:\\SOFTWARE\\Microsoft\\NET Framework Setup\\NDP\\v4\\Full'; Get-ChildItem 'C:\\Program Files\\dotnet\\shared'";
        try
        {
            var libraries = ReadLibraries();
            return RuntimeRules.Judge(libraries, Environment.Is64BitOperatingSystem) with
            {
                TechCommand = techCommand,
                TechDetail = RuntimeRules.Describe(libraries),
                Tables = RuntimeRules.BuildTables(libraries),
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read which runtime libraries are installed.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static List<RuntimeLibrary> ReadLibraries()
    {
        var libraries = new List<RuntimeLibrary>();
        AddVisualCpp(libraries);
        AddDotNetFramework(libraries);
        AddModernDotNet(libraries);
        return libraries;
    }

    /// <summary>The 2015, 2017, 2019 and 2022 redistributables share one runtime and one set of keys. The 32-bit one registers in the 32-bit view.</summary>
    private static void AddVisualCpp(List<RuntimeLibrary> libraries)
    {
        var current64 = ReadVisualCppVersion(RegistryView.Registry64, "x64");
        if (current64 is not null) libraries.Add(new RuntimeLibrary(RuntimeRules.VisualCppFamily, RuntimeRules.VisualCpp64Bit, RuntimeRules.CleanVersion(current64)));

        var current32 = ReadVisualCppVersion(RegistryView.Registry32, "x86") ?? ReadVisualCppVersion(RegistryView.Registry64, "x86");
        if (current32 is not null) libraries.Add(new RuntimeLibrary(RuntimeRules.VisualCppFamily, RuntimeRules.VisualCpp32Bit, RuntimeRules.CleanVersion(current32)));

        foreach (var program in InstalledPrograms.Read().Where(program => RuntimeRules.IsOlderVisualCppRedistributable(program.Name)))
            libraries.Add(new RuntimeLibrary(RuntimeRules.VisualCppFamily, program.Name.Replace("Microsoft ", string.Empty), program.Version ?? "Installed"));
    }

    private static string? ReadVisualCppVersion(RegistryView view, string architecture)
    {
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = hive.OpenSubKey($@"{VisualCppRuntimeKey}\{architecture}");
        return key?.GetValue("Installed") is 1 ? key.GetValue("Version") as string ?? "Installed" : null;
    }

    private static void AddDotNetFramework(List<RuntimeLibrary> libraries)
    {
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hive.OpenSubKey(DotNetFrameworkKey);
        if (key?.GetValue("Release") is int release && RuntimeRules.NameDotNetFramework(release) is { } version)
            libraries.Add(new RuntimeLibrary(RuntimeRules.DotNetFrameworkFamily, ".NET Framework 4.x", version));
    }

    /// <summary>The modern .NET runtimes sit one folder per version under Program Files\dotnet\shared.</summary>
    private static void AddModernDotNet(List<RuntimeLibrary> libraries)
    {
        var shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared");
        if (!Directory.Exists(shared)) return;

        (string Folder, string Name)[] runtimes = [("Microsoft.NETCore.App", ".NET Runtime"), ("Microsoft.WindowsDesktop.App", ".NET Desktop Runtime")];
        foreach (var (folder, name) in runtimes)
        {
            var runtimeFolder = Path.Combine(shared, folder);
            if (!Directory.Exists(runtimeFolder)) continue;

            foreach (var versionFolder in Directory.GetDirectories(runtimeFolder).Select(Path.GetFileName).OfType<string>())
                libraries.Add(new RuntimeLibrary(RuntimeRules.DotNetFamily, name, versionFolder));
        }
    }
}
