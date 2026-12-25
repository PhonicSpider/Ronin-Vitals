using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RoninVitals.Services;

/// <summary>
/// Makes every Windows library the app or the .NET code under it loads by name come from the Windows system folder. Left alone, .NET
/// looks in the app's own folder before the system folder for any library that isn't a protected Windows one (wintrust, pdh, wevtapi...),
/// so a file planted beside the app would be loaded into a program that runs as administrator. Libraries that aren't in the system
/// folder, such as the ones the app carries inside itself, are left to .NET as before.
/// </summary>
internal static class SystemLibraryResolver
{
    /// <summary>Runs before any other code in the app, so the first library each assembly loads is already covered.</summary>
    [ModuleInitializer]
    internal static void Start()
    {
        Install();
        ExtractedLibraryGuard.CheckBeforeAnythingLoads(); // checking signatures loads libraries, so it comes second
    }

    private static void Install()
    {
        AppDomain.CurrentDomain.AssemblyLoad += (_, loaded) => Register(loaded.LoadedAssembly);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Register(assembly);
        }
    }

    private static void Register(Assembly assembly)
    {
        // The core library's natives belong to the runtime itself and sit beside it.
        if (assembly == typeof(object).Assembly) return;

        try
        {
            NativeLibrary.SetDllImportResolver(assembly, Resolve);
        }
        catch (InvalidOperationException)
        {
            // This assembly already has its own resolver; it keeps it.
        }
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath) =>
        PathInSystemFolder(libraryName, Environment.SystemDirectory, File.Exists) is { } path && NativeLibrary.TryLoad(path, out var handle)
            ? handle
            : IntPtr.Zero;

    /// <summary>The full path of a library that exists in the system folder, or null (leave it to .NET) for anything else.</summary>
    internal static string? PathInSystemFolder(string libraryName, string systemDirectory, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(libraryName) || libraryName.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0) return null;

        var fileName = libraryName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? libraryName : libraryName + ".dll";
        var path = Path.Combine(systemDirectory, fileName);
        return fileExists(path) ? path : null;
    }
}
