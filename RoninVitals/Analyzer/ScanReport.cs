using System.Globalization;
using System.Text;

namespace RoninVitals.Analyzer;

/// <summary>Writes a finished scan as text a person can hand to someone, or as a file list for a spreadsheet. Pure: it builds the text and writes nothing.</summary>
public static class ScanReport
{
    private const int DefaultTopCount = 15;
    private const string LineBreak = "\r\n";

    public static string BuildText(DiskNode root, DateTimeOffset createdAt, int topCount = DefaultTopCount)
    {
        var text = new StringBuilder();
        var fileCount = DiskAnalysis.EnumerateFiles(root).Count();
        text.Append($"Disk report for {root.FullPath}").Append(LineBreak);
        text.Append($"Created {createdAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}").Append(LineBreak);
        text.Append($"Total size {SizeText.Describe(root.SizeBytes)} in {fileCount.ToString("N0", CultureInfo.InvariantCulture)} files").Append(LineBreak);

        AppendSection(text, $"Biggest items directly inside {root.FullPath}",
            root.Children.OrderByDescending(child => child.SizeBytes).ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase).Take(topCount)
                .Select(child => Row(SizeText.Describe(child.SizeBytes), child.Name)));
        AppendSection(text, "Largest files", FileRanking.Largest(root, topCount).Select(file => Row(SizeText.Describe(file.SizeBytes), file.FullPath)));
        AppendSection(text, "Where the space goes, by file type",
            DiskAnalysis.ExtensionBreakdown(root).Take(topCount).Select(stat => Row(stat.SizeDisplay, $"{stat.Extension} ({stat.FileCount.ToString("N0", CultureInfo.InvariantCulture)} files)")));

        var windowsPlaces = WindowsSpaceRules.Find(root).Where(finding => finding.WasFound).ToList();
        if (windowsPlaces.Count > 0)
            AppendSection(text, "Where Windows keeps space", windowsPlaces.Select(finding => Row(SizeText.Describe(finding.SizeBytes), finding.Location.Title)));

        text.Append(LineBreak).Append("Made by Ronin Vitals. The scan only read the disk and nothing was changed.").Append(LineBreak);
        return text.ToString();
    }

    /// <summary>The biggest files as comma separated values: path, size in bytes, and when each was last written (UTC, blank when unknown).</summary>
    public static string BuildFileListCsv(DiskNode root, int count)
    {
        var csv = new StringBuilder("Path,Size (bytes),Last written (UTC)").Append(LineBreak);
        foreach (var file in FileRanking.Largest(root, count))
        {
            var lastWritten = file.LastWriteUtc == default ? string.Empty : file.LastWriteUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            csv.Append(Quote(file.FullPath)).Append(',').Append(file.SizeBytes.ToString(CultureInfo.InvariantCulture)).Append(',').Append(lastWritten).Append(LineBreak);
        }

        return csv.ToString();
    }

    private static void AppendSection(StringBuilder text, string heading, IEnumerable<string> rows)
    {
        text.Append(LineBreak).Append(heading).Append(LineBreak);
        foreach (var row in rows) text.Append(row).Append(LineBreak);
    }

    private static string Row(string size, string label) => $"  {size,10}  {label}";

    // The semicolon is included because Excel splits on it in many countries.
    private static string Quote(string field) => field.IndexOfAny([',', ';', '"', '\r', '\n']) < 0 ? field : "\"" + field.Replace("\"", "\"\"") + "\"";
}
