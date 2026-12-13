using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RoninVitals.Services;

/// <summary>
/// The single-file app unpacks a few Microsoft libraries (WPF's native parts) into the account's temp folder, which other programs
/// running as the same account can write to, and reuses that folder on later starts. Before any of them is loaded, every one is
/// checked for a Microsoft signature and held open so it can't be swapped afterwards. This is what lets the app run from any folder.
/// </summary>
internal static class ExtractedLibraryGuard
{
    private const uint MessageBoxError = 0x10;

    // Held for the life of the program, so a checked library can't be replaced before it is loaded.
    private static readonly List<FileStream> HeldFiles = [];

    /// <summary>Runs before any other code in the app. Does nothing for a developer build, which has nothing unpacked.</summary>
    [ModuleInitializer]
    internal static void CheckBeforeAnythingLoads()
    {
        if (!ReleaseBuild.IsSingleFile) return;

        var programFolder = Path.GetDirectoryName(Environment.ProcessPath);
        var folders = ExtractedLibraryRules.FoldersToCheck(AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string, programFolder);

        var rejected = Check(folders, () => Environment.ProcessPath is { } path ? FileSignatures.Read(path) : FileSignature.Untrusted, HeldFiles);
        if (rejected.Count == 0) return;

        ShowMessage(ExtractedLibraryRules.FailureMessage(rejected, folders));
        Environment.Exit(1);
    }

    /// <summary>The files in these folders that must not be loaded. Every file that could be opened stays held in <paramref name="held"/>.</summary>
    internal static IReadOnlyList<string> Check(IEnumerable<string> folders, Func<FileSignature> runningProgram, List<FileStream> held)
    {
        List<ExtractedFile> files = [];
        foreach (var folder in folders.Where(Directory.Exists))
        {
            foreach (var path in SafeFiles(folder))
            {
                var handle = FileGuard.TryHold(path);
                if (handle is not null) held.Add(handle);
                files.Add(new ExtractedFile(path, handle is not null, handle is null ? FileSignature.Untrusted : FileSignatures.Read(path)));
            }
        }

        return ExtractedLibraryRules.Rejected(files, runningProgram);
    }

    /// <summary>A folder that can't be listed can't be vouched for, so it counts as holding a bad file.</summary>
    private static IEnumerable<string> SafeFiles(string folder)
    {
        try { return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return [Path.Combine(folder, "(unreadable folder)")]; }
    }

    // Plain Windows call: nothing from WPF is loaded yet.
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int MessageBox(IntPtr window, string text, string caption, uint type);

    private static void ShowMessage(string text) => MessageBox(IntPtr.Zero, text, "Ronin Vitals", MessageBoxError);
}
