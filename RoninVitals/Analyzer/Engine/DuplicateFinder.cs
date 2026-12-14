using System.IO;
using System.Security.Cryptography;

namespace RoninVitals.Analyzer;

/// <summary>
/// Finds files with identical contents in a finished scan. Files of different sizes can never match, so only files that share a
/// size are read, and each is hashed with SHA-256 to confirm. Read-only.
/// </summary>
public static class DuplicateFinder
{
    private const int FilesPerProgressReport = 200;

    /// <summary>A set of files with identical contents.</summary>
    public sealed record DuplicateGroup(long SizeBytes, string Hash, List<DiskNode> Files)
    {
        public int Count => Files.Count;

        /// <summary>Space freed by keeping one copy and removing the rest.</summary>
        public long WastedBytes => SizeBytes * (Count - 1);
    }

    /// <summary>Groups files that are not empty by exact size and keeps only the sizes shared by more than one file.</summary>
    public static List<List<DiskNode>> GroupBySizeCandidates(IEnumerable<DiskNode> files) => files
        .Where(file => !file.IsDirectory && file.SizeBytes > 0)
        .GroupBy(file => file.SizeBytes)
        .Where(group => group.Count() > 1)
        .Select(group => group.ToList())
        .ToList();

    /// <summary>The confirmed duplicate groups, the one wasting the most space first. A file that can't be read is left out.</summary>
    public static Task<List<DuplicateGroup>> FindDuplicatesAsync(DiskNode root, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => FindDuplicates(root, progress, cancellationToken), cancellationToken);

    private static List<DuplicateGroup> FindDuplicates(DiskNode root, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var candidates = GroupBySizeCandidates(DiskAnalysis.EnumerateFiles(root));
        var totalCandidates = candidates.Sum(group => group.Count);
        var hashedCount = 0;
        var groups = new List<DuplicateGroup>();

        foreach (var sameSizeFiles in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var filesByHash = new Dictionary<string, List<DiskNode>>();
            foreach (var file in sameSizeFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var hash = TryHash(file.FullPath);
                hashedCount++;
                if (hashedCount % FilesPerProgressReport == 0) progress?.Report($"Hashing {hashedCount:N0} / {totalCandidates:N0} candidate files");
                if (hash is null) continue;

                if (!filesByHash.TryGetValue(hash, out var sameContent)) filesByHash[hash] = sameContent = [];
                sameContent.Add(file);
            }

            groups.AddRange(filesByHash
                .Where(pair => pair.Value.Count > 1)
                .Select(pair => new DuplicateGroup(pair.Value[0].SizeBytes, pair.Key, pair.Value)));
        }

        return groups.OrderByDescending(group => group.WastedBytes).ToList();
    }

    private static string? TryHash(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
