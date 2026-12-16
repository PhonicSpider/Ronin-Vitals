using System.IO;
using System.Globalization;

namespace RoninVitals.Analyzer.Tools;

/// <summary>One file in a result list: what it is called, where it is, how big it is and when it was last written.</summary>
public sealed record FileRow(DiskNode Node, string Name, string FolderPath, string SizeText, string ModifiedText)
{
    /// <summary>The whole row as one phrase for a screen reader.</summary>
    public string AutomationName => string.IsNullOrEmpty(ModifiedText)
        ? $"{Name}, {SizeText}, in {FolderPath}"
        : $"{Name}, {SizeText}, {ModifiedText}, in {FolderPath}";

    public static FileRow From(DiskNode file, Func<DateTime, string> describeDate) => new(
        file,
        file.Name,
        Path.GetDirectoryName(file.FullPath) ?? string.Empty,
        Analyzer.SizeText.Describe(file.SizeBytes),
        file.LastWriteUtc == default ? string.Empty : describeDate(file.LastWriteUtc));

    public static string PlainDate(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
