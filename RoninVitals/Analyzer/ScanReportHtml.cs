using System.Globalization;
using System.Text;
using RoninVitals.Services;

namespace RoninVitals.Analyzer;

/// <summary>
/// The disk report as one self-contained web page in the app's colours. It carries no script and loads nothing from the internet,
/// and every name and path in it is encoded, because file names are not to be trusted. Pure: it builds the text and writes nothing.
/// </summary>
public static class ScanReportHtml
{
    public static string Build(DiskNode root, DateTimeOffset createdAt, Func<string, long?>? restorePointBytes = null)
    {
        var page = new StringBuilder(32 * 1024);
        var fileCount = DiskAnalysis.EnumerateFiles(root).Count().ToString("N0", CultureInfo.InvariantCulture);
        var title = $"Disk report for {root.FullPath}";

        page.AppendLine("<!DOCTYPE html>");
        page.AppendLine("<html lang=\"en\">");
        page.AppendLine("<head>");
        page.AppendLine("<meta charset=\"utf-8\">");
        page.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        page.AppendLine("<meta name=\"color-scheme\" content=\"dark\">");
        page.AppendLine("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">");
        page.AppendLine($"<title>{Encode(title)} - Ronin Vitals</title>");
        page.AppendLine("<style>");
        page.AppendLine(HtmlReportWriter.Stylesheet);
        page.AppendLine("</style>");
        page.AppendLine("</head>");
        page.AppendLine("<body>");
        page.AppendLine("<div class=\"page\">");
        page.AppendLine("<header class=\"masthead\">");
        page.AppendLine("<p class=\"brand\"><span>Ronin Vitals</span></p>");
        page.AppendLine($"<h1>{Encode(title)}</h1>");
        page.AppendLine("<dl class=\"facts\">");
        page.AppendLine($"<div><dt>Report created</dt><dd>{Encode(createdAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))}</dd></div>");
        page.AppendLine($"<div><dt>Total size</dt><dd>{Encode(SizeText.Describe(root.SizeBytes))}</dd></div>");
        page.AppendLine($"<div><dt>Files</dt><dd>{Encode(fileCount)}</dd></div>");
        page.AppendLine("</dl>");
        page.AppendLine("</header>");
        page.AppendLine("<main>");

        var number = 0;
        foreach (var section in ScanReport.Sections(root, restorePointBytes: restorePointBytes))
        {
            var id = $"list-{++number}";
            page.AppendLine("<div class=\"listing\">");
            page.AppendLine($"<h2 id=\"{id}\">{Encode(section.Heading)}</h2>");
            page.AppendLine($"<div class=\"table-wrap\" role=\"region\" aria-labelledby=\"{id}\" tabindex=\"0\">");
            page.AppendLine("<table class=\"data\"><thead><tr><th scope=\"col\">Size</th><th scope=\"col\">Item</th></tr></thead><tbody>");
            foreach (var row in section.Rows) page.AppendLine($"<tr class=\"row-normal\"><td>{Encode(row.Size)}</td><td>{Encode(row.Label)}</td></tr>");
            page.AppendLine("</tbody></table></div></div>");
        }

        page.AppendLine("</main>");
        page.AppendLine("<footer>");
        page.AppendLine("<p>Made by Ronin Vitals. The scan only read the disk and nothing was changed.</p>");
        page.AppendLine("<p>The report lists file and folder names, which can include your account name. Look it over before you share it.</p>");
        page.AppendLine("</footer>");
        page.AppendLine("</div>");
        page.AppendLine("</body>");
        page.AppendLine("</html>");
        return page.ToString();
    }

    private static string Encode(string text) => HtmlReportWriter.Encode(text);
}
