using System.Globalization;
using System.IO;
using System.Text;

namespace RoninVitals.Services;

/// <summary>The wording and file naming of crash reports. Pure, so it can be tested without a crash.</summary>
internal static class CrashReportRules
{
    private const string FilePrefix = "crash-";
    private const string FileExtension = ".log";

    public const int ReportsKept = 10;

    public static string BuildText(Exception exception, Version appVersion, DateTimeOffset when, string operatingSystem, string processArchitecture)
    {
        var text = new StringBuilder();
        text.AppendLine("Ronin Vitals stopped because of an unexpected error.");
        text.AppendLine($"Time:         {when.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
        text.AppendLine($"Version:      {appVersion}");
        text.AppendLine($"Windows:      {operatingSystem}");
        text.AppendLine($"Process type: {processArchitecture}");
        text.AppendLine();
        text.AppendLine(exception.ToString());
        return text.ToString();
    }

    public static string FileName(DateTimeOffset when) => FilePrefix + when.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + FileExtension;

    /// <summary>Of the crash reports already saved, the oldest ones beyond the number worth keeping. Names sort by date.</summary>
    public static IReadOnlyList<string> ReportsToDelete(IEnumerable<string> savedFileNames, int keep = ReportsKept) =>
        savedFileNames
            .Where(name => name.StartsWith(FilePrefix, StringComparison.Ordinal) && name.EndsWith(FileExtension, StringComparison.Ordinal))
            .OrderByDescending(name => name, StringComparer.Ordinal)
            .Skip(keep)
            .ToList();

    public static string UserMessage(string reportPath) =>
        "Ronin Vitals hit an unexpected problem and has to close." + Environment.NewLine + Environment.NewLine +
        "If it was in the middle of a change, check that change before relying on it. Details were saved to:" + Environment.NewLine + reportPath;
}

/// <summary>
/// Writes crash reports to a folder under the person's local application data. It never throws, because it runs while the app is
/// already failing, and it won't write through a folder link, because the app is elevated and the folder is the user's to change.
/// </summary>
internal static class CrashLog
{
    public static string Folder { get; } = PortableCopy.Place(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ronin Vitals", "Crash reports"), "Crash reports");

    /// <summary>Saves the report and returns its path, or null when it couldn't be saved.</summary>
    public static string? Write(Exception exception, Version appVersion, string operatingSystem, string processArchitecture) =>
        Write(Folder, exception, appVersion, DateTimeOffset.Now, operatingSystem, processArchitecture);

    internal static string? Write(string folder, Exception exception, Version appVersion, DateTimeOffset when, string operatingSystem, string processArchitecture)
    {
        try
        {
            Directory.CreateDirectory(folder);
            if (IsLinkOrInsideLink(folder)) return null;

            var path = Path.Combine(folder, CrashReportRules.FileName(when));
            File.WriteAllText(path, CrashReportRules.BuildText(exception, appVersion, when, operatingSystem, processArchitecture), Encoding.UTF8);

            foreach (var oldReport in CrashReportRules.ReportsToDelete(Directory.EnumerateFiles(folder).Select(Path.GetFileName)!))
            {
                try { File.Delete(Path.Combine(folder, oldReport)); }
                catch (Exception deleteFailure) when (deleteFailure is IOException or UnauthorizedAccessException) { /* an old report that can't be removed is harmless */ }
            }

            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>True when the folder, or the one holding it, is a link (a junction or symbolic link) that could lead the write somewhere else.</summary>
    private static bool IsLinkOrInsideLink(string folder)
    {
        var folderInfo = new DirectoryInfo(folder);
        return folderInfo.Attributes.HasFlag(FileAttributes.ReparsePoint)
               || (folderInfo.Parent?.Attributes.HasFlag(FileAttributes.ReparsePoint) ?? false);
    }
}
