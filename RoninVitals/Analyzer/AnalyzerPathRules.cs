using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>Decides what a typed or picked path means before anything is scanned.</summary>
public static class AnalyzerPathRules
{
    private const string NothingTyped = "Pick a drive from the list or type a folder path.";
    private const string NotFullPath = @"Type the full path, starting with a drive letter, for example C:\Users.";
    private const string DevicePath = @"That kind of path can't be scanned. Type a normal folder path, such as C:\Users.";
    private const string NotAPath = "That isn't a valid path.";

    public static AnalyzerPathResult Resolve(string? typedText)
    {
        var text = (typedText ?? string.Empty).Trim().Trim('"').Trim();
        if (text.Length == 0) return Rejected(NothingTyped);

        // Windows reads either slash, so a device path can be typed with either.
        var slashed = text.Replace('/', '\\');
        if (slashed.StartsWith(@"\\.\", StringComparison.Ordinal) || slashed.StartsWith(@"\\?\", StringComparison.Ordinal)) return Rejected(DevicePath);

        // "C:" alone means "the current folder on C" to Windows. Here it means the drive.
        if (text.Length == 2 && char.IsAsciiLetter(text[0]) && text[1] == ':') text += @"\";

        try
        {
            if (!Path.IsPathFullyQualified(text)) return Rejected(NotFullPath);
            return Classify(Path.GetFullPath(text));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return Rejected(NotAPath);
        }
    }

    private static AnalyzerPathResult Classify(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath) ?? fullPath;

        if (Directory.Exists(fullPath))
        {
            var isWholeDrive = IsDriveLetterRoot(root) && SamePath(fullPath, root);
            var kind = isWholeDrive ? AnalyzerTargetKind.Drive : AnalyzerTargetKind.Folder;
            return Found(isWholeDrive ? root : Path.TrimEndingDirectorySeparator(fullPath), kind, root);
        }

        if (File.Exists(fullPath)) return Found(fullPath, AnalyzerTargetKind.File, root);

        return Rejected($"Windows can't find {fullPath}.");
    }

    private static bool IsDriveLetterRoot(string root) => root.Length == 3 && char.IsAsciiLetter(root[0]) && root[1] == ':';

    private static bool SamePath(string first, string second) =>
        string.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);

    private static AnalyzerPathResult Found(string fullPath, AnalyzerTargetKind kind, string driveRoot) => new(new AnalyzerTarget(fullPath, kind, driveRoot), null);

    private static AnalyzerPathResult Rejected(string problem) => new(null, problem);
}
