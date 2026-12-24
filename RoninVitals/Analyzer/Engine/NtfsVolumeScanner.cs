using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RoninVitals.Analyzer;

/// <summary>One file or folder as Windows lists it inside its folder.</summary>
internal readonly record struct ListedItem(string Name, bool IsDirectory, long SizeBytes, DateTime LastWriteUtc, FileAttributes Attributes)
{
    private readonly long? _lengthBytes;

    /// <summary>The file's full length; the same as its size on disk unless set.</summary>
    public long LengthBytes { get => _lengthBytes ?? SizeBytes; init => _lengthBytes = value; }
}

/// <summary>
/// Fast scan for NTFS drives. It reads the volume's file table in large chunks, so every file and folder is listed in seconds,
/// then fills in sizes one folder at a time. Needs administrator rights to open the volume, and only ever reads it.
/// </summary>
internal sealed class NtfsVolumeScanner
{
    private const int ReadBufferSize = 524_288;
    private const int EntriesPerLogLine = 200_000;
    private const int FoldersPerProgressReport = 500;
    private const int FoldersPerLogLine = 5_000;

    public Task<DiskNode> ScanAsync(string rootPath, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() => Scan(rootPath, writeLog, progress, cancellationToken), cancellationToken);

    private static DiskNode Scan(string rootPath, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var volumeRoot = Path.GetPathRoot(rootPath) ?? rootPath;
        var devicePath = $@"\\.\{volumeRoot.TrimEnd('\\')}";

        writeLog($"[MFT] Opening volume {devicePath} for reading");
        using var volume = NativeMethods.CreateFile(
            devicePath,
            NativeMethods.GenericRead,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FileFlagBackupSemantics,
            IntPtr.Zero);

        if (volume.IsInvalid) throw new InvalidOperationException($"Cannot open volume {devicePath}. Make sure the app is running as Administrator.");

        writeLog("[MFT] Reading the file table");
        var entries = ReadEntries(volume, volumeRoot, writeLog, progress, cancellationToken);
        writeLog($"[MFT] {entries.Count:N0} entries found");

        writeLog($"[MFT] Building the tree under {rootPath}");
        var root = MftTreeBuilder.Build(entries, volumeRoot, rootPath, cancellationToken);

        writeLog("[MFT] Reading file sizes, one folder at a time");
        FillSizes(root, ListFolder, writeLog, progress, cancellationToken);

        MftTreeBuilder.AggregateSizes(root);
        writeLog("[MFT] Scan complete");
        return root;
    }

    // Loops FSCTL_ENUM_USN_DATA until the end of the table. Each reply starts with the 8-byte place to continue from,
    // followed by USN_RECORD_V2 records.
    private static Dictionary<ulong, MftEntry> ReadEntries(SafeFileHandle volume, string volumeRoot, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var entries = new Dictionary<ulong, MftEntry>(500_000);
        var request = new NativeMethods.MftEnumData { StartFileReferenceNumber = 0, LowUsn = 0, HighUsn = long.MaxValue };
        var buffer = Marshal.AllocHGlobal(ReadBufferSize);
        var nextLogAt = EntriesPerLogLine;

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var succeeded = NativeMethods.DeviceIoControl(
                    volume, NativeMethods.FsctlEnumUsnData, ref request, Marshal.SizeOf<NativeMethods.MftEnumData>(),
                    buffer, ReadBufferSize, out var bytesReturned, IntPtr.Zero);

                if (!succeeded)
                {
                    var errorCode = Marshal.GetLastWin32Error();
                    if (errorCode == NativeMethods.ErrorHandleEof) break;
                    throw new InvalidOperationException($"Reading the file table failed (Windows error {errorCode}).");
                }

                request.StartFileReferenceNumber = (ulong)Marshal.ReadInt64(buffer);
                AddRecords(buffer, (int)bytesReturned, entries);

                if (entries.Count >= nextLogAt)
                {
                    writeLog($"[MFT]   {entries.Count:N0} entries read so far");
                    progress?.Report(new ScanProgress(entries.Count, 0, volumeRoot));
                    nextLogAt += EntriesPerLogLine;
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return entries;
    }

    private static void AddRecords(IntPtr buffer, int bytesReturned, Dictionary<ulong, MftEntry> entries)
    {
        var offset = 8;
        while (offset < bytesReturned)
        {
            var record = Marshal.PtrToStructure<NativeMethods.UsnRecordV2>(buffer + offset);
            if (record.RecordLength == 0) break;

            if (record.MajorVersion == 2 && record.FileNameLength > 0)
            {
                var name = Marshal.PtrToStringUni(buffer + offset + record.FileNameOffset, record.FileNameLength / 2);
                if (!string.IsNullOrEmpty(name))
                {
                    var record48 = WithoutSequence(record.FileReferenceNumber);
                    entries[record48] = new MftEntry(
                        record48,
                        WithoutSequence(record.ParentFileReferenceNumber),
                        name,
                        (record.FileAttributes & NativeMethods.FileAttributeDirectory) != 0,
                        (FileAttributes)record.FileAttributes);
                }
            }

            offset += (int)record.RecordLength;
        }
    }

    // A file reference is a 48-bit record number plus a 16-bit sequence count. Dropping the count gives one stable key per record.
    private static ulong WithoutSequence(ulong reference) => reference & 0x0000_FFFF_FFFF_FFFF;

    // The file table has no sizes. One listing of each folder returns all its files with sizes, which is far cheaper than one call per file.
    internal static void FillSizes(DiskNode root, Func<string, IReadOnlyList<ListedItem>> listFolder, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var folders = new List<DiskNode>();
        long itemCount = 0;
        var pending = new Stack<DiskNode>([root]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            itemCount++;
            if (node.IsDirectory) folders.Add(node);
            foreach (var child in node.Children) pending.Push(child);
        }

        long foldersDone = 0;
        long foldersSkipped = 0;
        long bytesSized = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = cancellationToken };

        Parallel.ForEach(folders, options, folder =>
        {
            try
            {
                // Listing a link lists whatever it points at, which may be on another drive or a network share.
                if (!folder.IsLink || folder.Children.Count > 0) Interlocked.Add(ref bytesSized, FillFolder(folder, listFolder(folder.FullPath)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                folder.WasUnreadable = true;
                Interlocked.Increment(ref foldersSkipped);
            }

            var done = Interlocked.Increment(ref foldersDone);
            if (done % FoldersPerProgressReport == 0) progress?.Report(new ScanProgress(itemCount, Interlocked.Read(ref bytesSized), folder.FullPath));
            if (done % FoldersPerLogLine == 0) writeLog($"[MFT]   {done:N0} of {folders.Count:N0} folders sized");
        });

        if (foldersSkipped > 0) writeLog($"[MFT] {foldersSkipped:N0} folders could not be read, so the files in them have no size");
        progress?.Report(new ScanProgress(itemCount, Interlocked.Read(ref bytesSized), root.FullPath));
    }

    // Gives the folder's files their size, date and attributes from its listing, and returns the bytes added.
    // The file table lists a file with several names (hard links) under one of them only, so the others get their rows here.
    // Each name is counted, as the directory walk counts it.
    private static long FillFolder(DiskNode folder, IReadOnlyList<ListedItem> listing)
    {
        // Names are matched with their case, because a folder can hold both readme.txt and README.txt.
        var filesByName = new Dictionary<string, ListedItem>(listing.Count, StringComparer.Ordinal);
        foreach (var item in listing.Where(item => !item.IsDirectory)) filesByName[item.Name] = item;

        long bytes = 0;
        foreach (var child in folder.Children.Where(child => !child.IsDirectory))
        {
            if (!filesByName.Remove(child.Name, out var file)) continue;

            bytes += TakeListing(child, file);
        }

        foreach (var file in filesByName.Values)
        {
            var child = new DiskNode { Name = file.Name, FullPath = Path.Combine(folder.FullPath, file.Name), Parent = folder };
            bytes += TakeListing(child, file);
            folder.Children.Add(child);
        }

        // Only something the file table has no record of, such as a new subfolder, can still be missing here.
        folder.HasUnlistedContents = folder.Children.Count == 0 && listing.Count > 0;
        return bytes;
    }

    private static long TakeListing(DiskNode node, ListedItem file)
    {
        node.SizeBytes = file.SizeBytes;
        node.LengthBytes = file.LengthBytes;
        node.LastWriteUtc = file.LastWriteUtc;
        node.Attributes = file.Attributes;
        return file.SizeBytes;
    }

    private static IReadOnlyList<ListedItem> ListFolder(string folderPath) =>
        new DirectoryInfo(folderPath).EnumerateFileSystemInfos()
            .Select(entry => entry is FileInfo file
                ? new ListedItem(file.Name, IsDirectory: false, SizeOnDisk.Of(file.FullName, file.Length, file.Attributes), file.LastWriteTimeUtc, file.Attributes) { LengthBytes = file.Length }
                : new ListedItem(entry.Name, IsDirectory: true, 0, default, entry.Attributes))
            .ToList();
}
