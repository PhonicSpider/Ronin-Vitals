using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>One file or folder in a scan. A folder's size is the total of everything under it.</summary>
public sealed class DiskNode
{
    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }

    /// <summary>What Windows reported about the file during the scan, such as whether it lives in the cloud.</summary>
    public FileAttributes Attributes { get; set; }

    /// <summary>A junction or symbolic link. It is listed but never entered, so it has no children even though it points at a full folder.</summary>
    public bool IsLink { get; init; }

    /// <summary>A folder Windows would not let the scan read, so what is inside it is unknown.</summary>
    public bool WasUnreadable { get; set; }

    /// <summary>A folder with no rows under it that still has something in it, such as files that are hard links to files listed elsewhere.</summary>
    public bool HasUnlistedContents { get; set; }

    public long SizeBytes { get; set; }

    /// <summary>When a file was last written, in UTC. Not set for folders or when Windows won't say.</summary>
    public DateTime LastWriteUtc { get; set; }

    public DiskNode? Parent { get; set; }
    public List<DiskNode> Children { get; } = [];
}
