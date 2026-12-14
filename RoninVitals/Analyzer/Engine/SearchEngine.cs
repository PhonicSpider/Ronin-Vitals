using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>
/// Finds files and folders by name. A query with * or ? is matched against the whole name; plain text matches any part of a name,
/// ignoring case. Folders it can't open are skipped, so it still works without administrator rights. Read-only.
/// </summary>
public sealed class SearchEngine
{
    /// <summary>Searches every fixed drive, one drive per task, and returns all the matches.</summary>
    public async Task<List<SearchResult>> SearchAsync(string query, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];

        var drives = DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady).ToList();
        var searches = drives.Select(drive => Task.Run(() => SearchFolder(drive.RootDirectory.FullName, query, progress, cancellationToken), cancellationToken));

        var hitsPerDrive = await Task.WhenAll(searches);
        return [.. hitsPerDrive.SelectMany(hits => hits)];
    }

    /// <summary>Searches one folder and everything under it, without following junctions or links.</summary>
    internal static List<SearchResult> SearchFolder(string rootPath, string query, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var hits = new List<SearchResult>();
        if (string.IsNullOrWhiteSpace(query) || !Directory.Exists(rootPath)) return hits;

        var driveRoot = Path.GetPathRoot(rootPath) ?? rootPath;
        var pending = new Stack<PendingFolder>([new PendingFolder(new DirectoryInfo(rootPath), Depth: 0)]);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (folder, depth) = pending.Pop();
            if (depth <= 1) progress?.Report($"Searching {folder.FullName}");

            try
            {
                foreach (var entry in folder.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (entry is DirectoryInfo subfolder && !FileSystemHelpers.IsReparsePoint(subfolder)) pending.Push(new PendingFolder(subfolder, depth + 1));
                    if (FileSystemHelpers.MatchesQuery(entry.Name, query.Trim())) hits.Add(Describe(entry, driveRoot));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A folder that can't be opened, or that vanished mid-search, is skipped.
            }
        }

        return hits;
    }

    /// <summary>A folder waiting to be searched, and how far below the search root it is. Only the top levels are reported as progress.</summary>
    private sealed record PendingFolder(DirectoryInfo Folder, int Depth);

    private static SearchResult Describe(FileSystemInfo entry, string driveRoot)
    {
        var isDirectory = entry is DirectoryInfo;
        long sizeBytes = 0;
        var modified = DateTime.MinValue;

        try
        {
            modified = entry.LastWriteTime;
            if (entry is FileInfo file) sizeBytes = file.Length;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Details that can't be read stay at their defaults.
        }

        return new SearchResult(entry.Name, entry.FullName, driveRoot, isDirectory, sizeBytes, modified, DescribeType(entry.Name, isDirectory));
    }

    /// <summary>Worded as Explorer words it: "File Folder", "PNG File", "File".</summary>
    private static string DescribeType(string name, bool isDirectory)
    {
        if (isDirectory) return "File Folder";

        var extension = Path.GetExtension(name);
        return string.IsNullOrEmpty(extension) ? "File" : extension.TrimStart('.').ToUpperInvariant() + " File";
    }
}
