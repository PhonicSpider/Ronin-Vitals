using System.IO;

namespace RoninVitals.Services;

/// <summary>A file .NET unpacked from the single-file app, with whether it could be held and who signed it.</summary>
internal sealed record ExtractedFile(string Path, bool Held, FileSignature Signature);

/// <summary>Which of the files .NET unpacks for the single-file app may be loaded into a program that runs as administrator.</summary>
internal static class ExtractedLibraryRules
{
    private const string MicrosoftOrganization = "O=Microsoft Corporation";

    /// <summary>
    /// The folders .NET unpacked libraries into: its list of native library folders, minus the folder the program itself sits in
    /// (that folder holds the program, which is not unpacked, and may be anywhere the person put it).
    /// </summary>
    public static IReadOnlyList<string> FoldersToCheck(string? nativeSearchDirectories, string? programFolder)
    {
        if (string.IsNullOrWhiteSpace(nativeSearchDirectories)) return [];

        var program = Normalize(programFolder);
        return nativeSearchDirectories
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathRooted)
            .Select(Normalize)
            .Where(folder => !folder.Equals(program, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The paths of files that must not be loaded. A file passes only if it was held and has a valid signature from Microsoft or from the program's own publisher.</summary>
    public static IReadOnlyList<string> Rejected(IEnumerable<ExtractedFile> files, Func<FileSignature> runningProgram)
    {
        FileSignature? running = null;
        return files
            .Where(file => !(file.Held && IsTrusted(file.Signature, () => running ??= runningProgram())))
            .Select(file => file.Path)
            .ToList();
    }

    private static bool IsTrusted(FileSignature signature, Func<FileSignature> runningProgram) =>
        signature.IsValid && signature.Publisher is { Length: > 0 } publisher
        && (IsMicrosoft(publisher) || PublisherRules.IsSamePublisher(runningProgram(), signature));

    /// <summary>True when the signing certificate was issued to Microsoft Corporation (its CN varies: .NET, Microsoft Windows, Microsoft Corporation).</summary>
    internal static bool IsMicrosoft(string publisher) =>
        publisher.Split(',', StringSplitOptions.TrimEntries).Any(part => part.Equals(MicrosoftOrganization, StringComparison.OrdinalIgnoreCase));

    /// <summary>What to tell the person: which files, and which folder to delete so Windows unpacks fresh ones.</summary>
    public static string FailureMessage(IReadOnlyList<string> rejectedPaths, IEnumerable<string> checkedFolders)
    {
        var names = string.Join(", ", rejectedPaths.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).Take(3));
        var folder = checkedFolders.FirstOrDefault(candidate => rejectedPaths[0].StartsWith(candidate, StringComparison.OrdinalIgnoreCase)) ?? Path.GetDirectoryName(rejectedPaths[0]);
        return $"Ronin Vitals didn't start because a file it unpacks for itself ({names}) isn't the signed Microsoft file it should be, " +
               "and it runs with administrator rights. Something may have changed it.\n\n" +
               $"Delete this folder and start Ronin Vitals again:\n{folder}\n\nIf this appears again, download Ronin Vitals again from its GitHub page.";
    }

    private static string Normalize(string? folder) => (folder ?? string.Empty).Trim().TrimEnd('\\', '/');
}
