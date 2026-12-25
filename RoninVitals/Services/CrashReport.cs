using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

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
/// already failing, and it won't write through a folder link, because the app may be running as administrator and the folder is the user's to change.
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
            var name = CrashReportRules.FileName(when);
            // Held open until the old reports are pruned, so the folder can't be swapped for a link in the meantime.
            using var report = CrashReportFile.TryCreate(folder, name);
            if (report is null) return null;

            using var writer = new StreamWriter(report, Encoding.UTF8);
            writer.Write(CrashReportRules.BuildText(exception, appVersion, when, operatingSystem, processArchitecture));
            writer.Flush();

            foreach (var oldReport in CrashReportRules.ReportsToDelete(Directory.EnumerateFiles(folder).Select(Path.GetFileName)!))
            {
                try { File.Delete(Path.Combine(folder, oldReport)); }
                catch (Exception deleteFailure) when (deleteFailure is IOException or UnauthorizedAccessException) { /* an old report that can't be removed is harmless */ }
            }

            return Path.Combine(folder, name);
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>
/// Creates a crash report that is certain to be inside its folder. While it is open, Windows won't let that folder or any
/// folder above it be renamed, and a folder with a file in it can't be turned into a link, so the checks made here stay true.
/// </summary>
internal static class CrashReportFile
{
    private const uint GenericWrite = 0x40000000;
    private const uint DeleteAccess = 0x00010000;
    private const uint ShareAll = 0x00000007;
    private const uint ShareRead = 0x00000001;
    private const uint CreateNew = 1;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const int FileDispositionInfo = 4;

    /// <summary>
    /// A new, empty report open for writing. Null when the name is already taken (by a file or a planted link), or when the
    /// folder, or the one holding it, is a link that would put the report somewhere else.
    /// </summary>
    public static FileStream? TryCreate(string folder, string fileName)
    {
        // OpenReparsePoint makes a link already sitting at this name count as taken, instead of being followed.
        var handle = CreateFile(Path.Combine(folder, fileName), GenericWrite | DeleteAccess, ShareRead, IntPtr.Zero, CreateNew, OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        if (IsInside(handle, folder, fileName) && !IsLinkOrInsideLink(folder)) return new FileStream(handle, FileAccess.Write);

        // Still empty: remove it by its handle, which is sure to be the file just made whatever its path now leads to.
        byte delete = 1;
        SetFileInformationByHandle(handle, FileDispositionInfo, ref delete, sizeof(byte));
        handle.Dispose();
        return null;
    }

    private static bool IsInside(SafeFileHandle file, string folder, string fileName)
    {
        using var folderHandle = CreateFile(folder, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        return !folderHandle.IsInvalid
               && FinalPath(folderHandle) is { } folderPath
               && string.Equals(FinalPath(file), Path.Combine(folderPath, fileName), StringComparison.OrdinalIgnoreCase);
    }

    private static string? FinalPath(SafeFileHandle handle)
    {
        var path = new char[short.MaxValue];
        var length = GetFinalPathNameByHandle(handle, path, (uint)path.Length, 0);
        return length > 0 && length < path.Length ? new string(path, 0, (int)length) : null;
    }

    private static bool IsLinkOrInsideLink(string folder)
    {
        var folderInfo = new DirectoryInfo(folder);
        return folderInfo.Attributes.HasFlag(FileAttributes.ReparsePoint)
               || (folderInfo.Parent?.Attributes.HasFlag(FileAttributes.ReparsePoint) ?? false);
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint pathLength, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref byte information, int informationSize);
}
