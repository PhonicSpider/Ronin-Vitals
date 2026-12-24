using System.Buffers;
using System.IO;
using System.Security.Cryptography;

namespace RoninVitals.Analyzer;

/// <summary>
/// Finds files with identical contents in a finished scan. Files of different sizes can never match, so only files that share a
/// size are read, and each is hashed with SHA-256 to confirm. Read-only.
/// </summary>
public static class DuplicateFinder
{
    /// <summary>A set of files with identical contents.</summary>
    public sealed record DuplicateGroup(long SizeBytes, string Hash, List<DiskNode> Files)
    {
        public int Count => Files.Count;

        /// <summary>Space freed by keeping the first copy and removing the rest: what the others take on disk.</summary>
        public long WastedBytes => Files.Skip(1).Sum(file => file.SizeBytes);
    }

    /// <summary>Groups files that are not empty and at least <paramref name="minimumBytes"/> big by exact size, and keeps only the sizes shared by more than one file.</summary>
    public static List<List<DiskNode>> GroupBySizeCandidates(IEnumerable<DiskNode> files, long minimumBytes = 1) => files
        .Where(file => !file.IsDirectory && file.LengthBytes > 0 && file.LengthBytes >= minimumBytes)
        .GroupBy(file => file.LengthBytes)
        .Where(group => group.Count() > 1)
        .Select(group => group.ToList())
        .ToList();

    /// <summary>The confirmed duplicate groups, the one wasting the most space first. A file that can't be read is left out.</summary>
    public static Task<List<DuplicateGroup>> FindDuplicatesAsync(DiskNode root, IProgress<string>? progress = null, CancellationToken cancellationToken = default, long minimumBytes = 1) =>
        Task.Run(() => FindDuplicates(root, progress, cancellationToken, minimumBytes), cancellationToken);

    private static List<DuplicateGroup> FindDuplicates(DiskNode root, IProgress<string>? progress, CancellationToken cancellationToken, long minimumBytes)
    {
        var candidates = GroupBySizeCandidates(DiskAnalysis.EnumerateFiles(root), minimumBytes);
        var totalFiles = candidates.Sum(group => group.Count);
        var totalBytes = candidates.Sum(group => group[0].LengthBytes * group.Count);
        var checkedFiles = 0;
        long checkedBytes = 0;
        var filesSinceReport = 0;
        long bytesSinceReport = 0;
        var groups = new List<DuplicateGroup>();

        foreach (var sameSizeFiles in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var filesByHash = new Dictionary<string, List<DiskNode>>();
            var seenFiles = new HashSet<FileIdentity>();
            foreach (var file in sameSizeFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var content = TryHash(file, cancellationToken);
                checkedFiles++;
                checkedBytes += file.LengthBytes;
                filesSinceReport++;
                bytesSinceReport += file.LengthBytes;
                if (DuplicateProgress.IsDue(filesSinceReport, bytesSinceReport))
                {
                    progress?.Report(DuplicateProgress.Describe(checkedFiles, totalFiles, checkedBytes, totalBytes));
                    filesSinceReport = 0;
                    bytesSinceReport = 0;
                }

                if (content is not { } read) continue;

                // Paths that are hard links to one file are one copy on disk, so removing one frees nothing.
                if (!seenFiles.Add(read.Identity)) continue;

                if (!filesByHash.TryGetValue(read.Hash, out var sameContent)) filesByHash[read.Hash] = sameContent = [];
                sameContent.Add(file);
            }

            groups.AddRange(filesByHash
                .Where(pair => pair.Value.Count > 1)
                .Select(pair => new DuplicateGroup(pair.Value[0].LengthBytes, pair.Key, pair.Value)));
        }

        return groups.OrderByDescending(group => group.WastedBytes).ToList();
    }

    private const int ReadBufferBytes = 256 * 1024;

    // FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS: cloud files that are not stored on this PC.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    /// <summary>True for a file whose contents live in the cloud. Reading it would download it, which a read-only scan must not do.</summary>
    public static bool IsCloudPlaceholder(FileAttributes attributes) => (attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;

    private readonly record struct FileContent(string Hash, FileIdentity Identity);

    /// <summary>Hashes the file in chunks so Stop takes effect even in the middle of a huge file. Returns null for a file that can't or shouldn't be read.</summary>
    private static FileContent? TryHash(DiskNode file, CancellationToken cancellationToken)
    {
        // The scan already recorded the attributes, so they are not asked for again: that second lookup per file cost more than half the time.
        if (IsCloudPlaceholder(file.Attributes)) return null;

        var path = file.FullPath;
        try
        {
            // The stream's own buffer is switched off because the reads below are already large. The read buffer is borrowed, not
            // allocated, because a scan can hash tens of thousands of files and a fresh buffer for each would swamp the memory manager.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            var identity = FileIdentity.Of(stream.SafeFileHandle) ?? new FileIdentity(0, 0, path);
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(stream.Length + 1, ReadBufferBytes));
            try
            {
                int bytesRead;
                while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    hasher.AppendData(buffer, 0, bytesRead);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            return new FileContent(Convert.ToHexString(hasher.GetHashAndReset()), identity);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
