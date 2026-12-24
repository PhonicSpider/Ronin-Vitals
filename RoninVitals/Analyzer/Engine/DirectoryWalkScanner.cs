using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>
/// Walks a folder tree one directory at a time. Used for drives that are not NTFS and when the fast scan can't run.
/// File sizes come back with each directory listing, so no file is opened.
/// See <see cref="SizeOnDisk"/> for the few files that are asked about again.
/// </summary>
internal sealed class DirectoryWalkScanner
{
    // Progress goes to the window thread, so it is sent in batches: one message per folder would crowd out a click on Cancel.
    private const int FoldersPerProgressReport = 500;

    public Task<DiskNode> ScanAsync(string rootPath, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() => Scan(rootPath, writeLog, progress, cancellationToken), cancellationToken);

    // Keeps its own list of folders still to read instead of calling itself, so a very deep tree can't overflow the stack.
    internal static DiskNode Scan(string rootPath, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var tally = new Tally();
        var root = NewFolder(rootPath, parent: null);
        var pending = new Stack<DiskNode>([root]);
        var foldersRead = 0;

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            if (++foldersRead % FoldersPerProgressReport == 0) progress?.Report(new ScanProgress(tally.Items, tally.Bytes, folder.FullPath));

            ReadFolder(folder, pending, tally, writeLog, cancellationToken);
        }

        MftTreeBuilder.AggregateSizes(root);
        progress?.Report(new ScanProgress(tally.Items, tally.Bytes, rootPath));
        return root;
    }

    private static DiskNode NewFolder(string path, DiskNode? parent) => new()
    {
        Name = Path.GetFileName(path) is { Length: > 0 } name ? name : path,
        FullPath = path,
        IsDirectory = true,
        Parent = parent,
    };

    private static void ReadFolder(DiskNode folder, Stack<DiskNode> pending, Tally tally, Action<string> writeLog, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var entry in new DirectoryInfo(folder.FullPath).EnumerateFileSystemInfos())
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddEntry(folder, entry, pending, tally, writeLog);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            folder.WasUnreadable = true;
            writeLog($"[Walk] Skipped '{folder.FullPath}': {exception.Message}");
        }
    }

    private static void AddEntry(DiskNode folder, FileSystemInfo entry, Stack<DiskNode> pending, Tally tally, Action<string> writeLog)
    {
        try
        {
            tally.Items++;
            switch (entry)
            {
                case FileInfo file:
                    var onDisk = SizeOnDisk.Of(file.FullName, file.Length, file.Attributes);
                    folder.Children.Add(new DiskNode
                    {
                        Name = file.Name,
                        FullPath = file.FullName,
                        SizeBytes = onDisk,
                        LengthBytes = file.Length,
                        LastWriteUtc = file.LastWriteTimeUtc,
                        Attributes = file.Attributes,
                        Parent = folder,
                    });
                    tally.Bytes += onDisk;
                    break;

                // A junction or symbolic link is listed but never entered: it could loop, or count space that lives elsewhere.
                case DirectoryInfo link when FileSystemHelpers.IsReparsePoint(link):
                    folder.Children.Add(new DiskNode { Name = link.Name, FullPath = link.FullName, IsDirectory = true, IsLink = true, Parent = folder });
                    break;

                case DirectoryInfo directory:
                    var child = NewFolder(directory.FullName, folder);
                    folder.Children.Add(child);
                    pending.Push(child);
                    break;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            writeLog($"[Walk] Skipped '{entry.FullName}': {exception.Message}");
        }
    }

    private sealed class Tally
    {
        public long Items;
        public long Bytes;
    }
}
