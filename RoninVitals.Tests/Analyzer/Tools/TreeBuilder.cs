using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

/// <summary>Builds small scan trees for tests. Paths are made from the parent's path, so lookups by path work the way a real scan's do.</summary>
internal static class TreeBuilder
{
    public static DiskNode Folder(string path, params DiskNode[] children)
    {
        var folder = new DiskNode { Name = NameOf(path), FullPath = path, IsDirectory = true };
        foreach (var child in children)
        {
            child.Parent = folder;
            folder.Children.Add(child);
            folder.SizeBytes += child.SizeBytes;
        }

        return folder;
    }

    public static DiskNode File(string path, long sizeBytes, DateTime? lastWriteUtc = null) =>
        new() { Name = NameOf(path), FullPath = path, SizeBytes = sizeBytes, LastWriteUtc = lastWriteUtc ?? default };

    private static string NameOf(string path)
    {
        var trimmed = path.TrimEnd('\\');
        var cut = trimmed.LastIndexOf('\\');
        return cut < 0 ? trimmed : trimmed[(cut + 1)..];
    }
}
