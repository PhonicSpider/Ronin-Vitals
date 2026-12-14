using System.IO;
using System.IO.Enumeration;

namespace RoninVitals.Analyzer;

/// <summary>Small checks the scanners share: links, long paths and name matching.</summary>
public static class FileSystemHelpers
{
    /// <summary>The old Windows path limit. Paths this long or longer need the extended prefix.</summary>
    public const int LegacyMaxPath = 260;

    /// <summary>
    /// True for a junction, symbolic link or mount point. Scanners must not follow these: doing so can count the same
    /// space twice or loop forever. An entry whose attributes can't be read counts as one, so it is skipped.
    /// </summary>
    public static bool IsReparsePoint(FileSystemInfo entry)
    {
        try
        {
            return (entry.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>A plain query matches as a substring. A query with * or ? matches as a wildcard. Case never matters.</summary>
    /// <summary>
    /// True when the folder, or any folder above it, is a junction, symbolic link or mount point. The file table lists a link
    /// as an empty folder and has no path through it, so the fast scan can't be trusted there. A drive root never counts.
    /// </summary>
    public static bool PassesThroughLink(string folderPath)
    {
        for (var folder = new DirectoryInfo(folderPath); folder?.Parent is not null; folder = folder.Parent)
        {
            if (IsReparsePoint(folder)) return true;
        }

        return false;
    }

    public static bool MatchesQuery(string name, string query)
    {
        if (string.IsNullOrEmpty(name)) return false;

        var isWildcard = query.Contains('*') || query.Contains('?');
        return isWildcard
            ? FileSystemName.MatchesSimpleExpression(query, name, ignoreCase: true)
            : name.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public static bool ExceedsLegacyMaxPath(string path) => !string.IsNullOrEmpty(path) && path.Length >= LegacyMaxPath;

    /// <summary>Adds the \\?\ prefix to a rooted local path so it can go past the old limit. Network and relative paths are returned as they are.</summary>
    public static string ToExtendedPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return path;
        return Path.IsPathRooted(path) ? @"\\?\" + path : path;
    }
}
