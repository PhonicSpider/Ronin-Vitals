using System.Globalization;
using System.Text;

namespace RoninVitals.Analyzer;

/// <summary>One line of a report: a size and what it belongs to.</summary>
internal sealed record ReportLine(string Size, string Label);

/// <summary>One titled list in a report.</summary>
internal sealed record ReportSection(string Heading, IReadOnlyList<ReportLine> Rows);

/// <summary>Writes a finished scan as text a person can hand to someone, or as a file list for a spreadsheet. Pure: it builds the text and writes nothing.</summary>
public static class ScanReport
{
    private const int DefaultTopCount = 15;
    private const string LineBreak = "\r\n";

    public static string BuildText(DiskNode root, DateTimeOffset createdAt, int topCount = DefaultTopCount, Func<string, long?>? restorePointBytes = null)
    {
        var text = new StringBuilder();
        var fileCount = DiskAnalysis.EnumerateFiles(root).Count();
        text.Append($"Disk report for {root.FullPath}").Append(LineBreak);
        text.Append($"Created {createdAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}").Append(LineBreak);
        text.Append($"Total size {SizeText.Describe(root.SizeBytes)} in {fileCount.ToString("N0", CultureInfo.InvariantCulture)} files").Append(LineBreak);

        foreach (var section in Sections(root, topCount, restorePointBytes))
            AppendSection(text, section.Heading, section.Rows.Select(row => Row(row.Size, row.Label)));

        text.Append(LineBreak).Append("Made by Ronin Vitals. The scan only read the disk and nothing was changed.").Append(LineBreak);
        return text.ToString();
    }

    /// <summary>The lists a report is made of, shared by the text and web page forms. A list with nothing in it is left out.</summary>
    internal static IEnumerable<ReportSection> Sections(DiskNode root, int topCount = DefaultTopCount, Func<string, long?>? restorePointBytes = null)
    {
        yield return new($"Biggest items directly inside {root.FullPath}",
            root.Children.OrderByDescending(child => child.SizeBytes).ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase).Take(topCount)
                .Select(child => new ReportLine(SizeText.Describe(child.SizeBytes), child.Name)).ToList());
        yield return new("Largest files",
            FileRanking.Largest(root, topCount).Select(file => new ReportLine(SizeText.Describe(file.SizeBytes), file.FullPath)).ToList());
        yield return new("Where the space goes, by file type",
            DiskAnalysis.ExtensionBreakdown(root).Take(topCount)
                .Select(stat => new ReportLine(stat.SizeDisplay, $"{stat.Extension} ({stat.FileCount.ToString("N0", CultureInfo.InvariantCulture)} files)")).ToList());

        var windowsPlaces = WindowsSpaceRules.Find(root, restorePointBytes).Where(finding => finding.WasFound)
            .Select(finding => new ReportLine(SizeText.Describe(finding.SizeBytes), finding.Location.Title)).ToList();
        if (windowsPlaces.Count > 0) yield return new("Where Windows keeps space", windowsPlaces);

        var stores = BigStoreRules.Find(root).Take(topCount)
            .Select(store => new ReportLine(SizeText.Describe(store.Node.SizeBytes), $"{store.Kind.Title}: {store.Node.FullPath}")).ToList();
        if (stores.Count > 0) yield return new("Big stores that are easy to forget", stores);

        var unread = ScanCoverage.Of(root).UnreadableFolders;
        if (unread.Count > 0)
        {
            var lines = unread.Take(topCount).Select(folder => new ReportLine("unknown", folder.FullPath)).ToList();
            if (unread.Count > topCount) lines.Add(new ReportLine("unknown", $"and {(unread.Count - topCount).ToString("N0", CultureInfo.InvariantCulture)} more folders"));
            yield return new("Folders the scan could not read", lines);
        }
    }

    /// <summary>The biggest files as comma separated values: path, size in bytes, and when each was last written (UTC, blank when unknown).</summary>
    public static string BuildFileListCsv(DiskNode root, int count)
    {
        var csv = new StringBuilder("Path,Size on disk (bytes),Last written (UTC)").Append(LineBreak);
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
