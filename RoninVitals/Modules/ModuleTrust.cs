using RoninVitals.Services;

namespace RoninVitals.Modules;

/// <summary>
/// Decides whether a file beside the app may be loaded into it. Release builds accept only files signed by the same publisher as the
/// running program. Only a debug build run from Visual Studio loads an unsigned file (see <see cref="ReleaseBuild.AllowsUnsignedAddOns"/>).
/// </summary>
internal static class ModuleTrust
{
    // Checking the program's own signature means reading all of it, so it is done once however many files are asked about.
    private static readonly Lazy<FileSignature> RunningProgram = new(() =>
        Environment.ProcessPath is { } path ? FileSignatures.Read(path) : FileSignature.Untrusted);

    public static bool IsTrusted(string path) => IsTrusted(path, ReleaseBuild.AllowsUnsignedAddOns, () => RunningProgram.Value, FileSignatures.Read);

    internal static bool IsTrusted(string path, bool allowUnsigned, Func<FileSignature> runningProgram, Func<string, FileSignature> readSignature) =>
        allowUnsigned || PublisherRules.IsSamePublisher(runningProgram(), readSignature(path));
}
