namespace RoninVitals.Analyzer;

/// <summary>One drive in the drop-down. Reads as a person would say it: "C:\ (Windows, 475.9 GB)".</summary>
public sealed record DriveChoice(string Root, string Label, long TotalBytes)
{
    public override string ToString() =>
        Label.Length == 0 ? $"{Root} ({SizeText.Describe(TotalBytes)})" : $"{Root} ({Label}, {SizeText.Describe(TotalBytes)})";
}
