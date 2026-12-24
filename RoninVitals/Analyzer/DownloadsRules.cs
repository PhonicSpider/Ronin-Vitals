using System.IO;

namespace RoninVitals.Analyzer;

public enum DownloadKind
{
    Installer,
    DiscImage,
    Archive,
}

/// <summary>A file in Downloads that is usually safe to look at when clearing space.</summary>
public sealed record DownloadFile(DiskNode Node, DownloadKind Kind);

/// <summary>Finds installers, disc images and archives in the signed-in person's Downloads folder, oldest first. Read-only.</summary>
public static class DownloadsRules
{
    private static readonly Dictionary<string, DownloadKind> KindOfExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".exe"] = DownloadKind.Installer, [".msi"] = DownloadKind.Installer, [".msix"] = DownloadKind.Installer,
        [".msixbundle"] = DownloadKind.Installer, [".appx"] = DownloadKind.Installer, [".appxbundle"] = DownloadKind.Installer,
        [".msu"] = DownloadKind.Installer,
        [".iso"] = DownloadKind.DiscImage, [".img"] = DownloadKind.DiscImage,
        [".zip"] = DownloadKind.Archive, [".7z"] = DownloadKind.Archive, [".rar"] = DownloadKind.Archive, [".tar"] = DownloadKind.Archive,
        [".gz"] = DownloadKind.Archive, [".tgz"] = DownloadKind.Archive, [".bz2"] = DownloadKind.Archive, [".xz"] = DownloadKind.Archive,
        [".cab"] = DownloadKind.Archive,
    };

    /// <summary>
    /// The part of the scan that is Downloads: the Downloads folder when the scan holds it, the whole scan when the scan is inside it,
    /// and null when the scan does not reach it.
    /// </summary>
    public static DiskNode? FindScope(DiskNode scanRoot, string downloadsFolder)
    {
        var downloads = Path.TrimEndingDirectorySeparator(downloadsFolder);
        if (IsSameOrInside(scanRoot.FullPath, downloads)) return scanRoot;

        var node = scanRoot;
        while (node is not null && IsSameOrInside(downloads, node.FullPath))
        {
            if (Same(node.FullPath, downloads)) return node;
            node = node.Children.FirstOrDefault(child => child.IsDirectory && IsSameOrInside(downloads, child.FullPath));
        }

        return null;
    }

    /// <summary>Oldest first by the last write time. Files with no recorded time come last, biggest first.</summary>
    public static List<DownloadFile> Find(DiskNode scope, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return DiskAnalysis.EnumerateFiles(scope)
            .Select(file => KindOfExtension.TryGetValue(Path.GetExtension(file.Name), out var kind) ? new DownloadFile(file, kind) : null)
            .OfType<DownloadFile>()
            .OrderBy(found => found.Node.LastWriteUtc == default)
            .ThenBy(found => found.Node.LastWriteUtc)
            .ThenByDescending(found => found.Node.SizeBytes)
            .ToList();
    }

    private static bool Same(string first, string second) =>
        string.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);

    private static bool IsSameOrInside(string path, string folder)
    {
        if (Same(path, folder)) return true;

        var prefix = Path.TrimEndingDirectorySeparator(folder);
        if (!prefix.EndsWith('\\')) prefix += '\\';
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
