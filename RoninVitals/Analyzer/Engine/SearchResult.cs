namespace RoninVitals.Analyzer;

/// <summary>One file or folder found by a name search.</summary>
public sealed record SearchResult(string Name, string FullPath, string DriveRoot, bool IsDirectory, long SizeBytes, DateTime DateModified, string FileType)
{
    /// <summary>Empty for folders and for files whose size is unknown.</summary>
    public string SizeDisplay => SizeBytes <= 0 ? string.Empty : SizeText.Describe(SizeBytes);

    public override string ToString() => $"{Name}, {FileType}{(SizeBytes > 0 ? ", " + SizeDisplay : string.Empty)}";
}
