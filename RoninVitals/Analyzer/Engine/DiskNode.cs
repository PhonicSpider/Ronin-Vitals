namespace RoninVitals.Analyzer;

/// <summary>One file or folder in a scan. A folder's size is the total of everything under it.</summary>
public sealed class DiskNode
{
    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }
    public long SizeBytes { get; set; }

    /// <summary>When a file was last written, in UTC. Not set for folders or when Windows won't say.</summary>
    public DateTime LastWriteUtc { get; set; }

    public DiskNode? Parent { get; set; }
    public List<DiskNode> Children { get; } = [];
}
