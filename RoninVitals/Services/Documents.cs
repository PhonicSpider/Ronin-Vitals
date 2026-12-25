using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using RoninVitals.Models;

namespace RoninVitals.Services;

public sealed record Document(string Id, string Title, Func<string> Load)
{
    public string Html => Load();
}

public sealed record DocumentCategory(string Id, string Title, IReadOnlyList<Document> Documents);

/// <summary>
/// The built-in how-to pages. Each is one HTML file under Assets\Docs\&lt;category&gt;, built into the program, so it works without
/// internet and the file check covers it. A new page is just a new file: its title is its first heading and its place is its name.
/// </summary>
internal static class Documents
{
    private static readonly (string Id, string Title)[] Categories =
    [
        ("errors", "Errors and crashes"),
        ("logs", "Logs"),
        ("devices", "Devices and drivers"),
        ("drives", "Drives and storage"),
        ("network", "Network and Wi-Fi"),
        ("performance", "Speed, heat and battery"),
        ("windows", "Windows and updates"),
        ("sound", "Sound, printers and sleep"),
        ("security", "Security"),
        ("vitals", "About Ronin Vitals"),
    ];

    // The same look as the project's audit report.
    private const string Style =
        ":root{color-scheme:dark}*{box-sizing:border-box}html{background:#000}"
        + "body{font:15px/1.6 'Segoe UI',system-ui,sans-serif;color:#ece7e6;background:#000;margin:0;padding:12px 26px 48px}"
        + "h1{font-size:26px;margin:8px 0 14px;color:#ff3b30}h2{font-size:19px;margin:30px 0 10px;padding-bottom:5px;color:#ff8c1a;border-bottom:2px solid #dc143c}"
        + "a{color:#22d3ee}.box{background:#121010;border:1px solid #3a2224;border-left:4px solid #dc143c;border-radius:6px;padding:2px 18px;margin:14px 0}"
        + ".wrap{overflow-x:auto}table{border-collapse:collapse;width:100%;margin:8px 0 14px;font-size:14px}"
        + "th,td{border:1px solid #3a2224;padding:6px 10px;text-align:left;vertical-align:top}th{background:#2a0a10;color:#ff8c1a}"
        + "code{font-family:Consolas,monospace;font-size:13px;color:#22d3ee;overflow-wrap:anywhere}"
        + "pre{background:#121010;border:1px solid #3a2224;border-radius:6px;padding:10px 14px;white-space:pre-wrap}"
        + "pre.sample{border-left:4px solid #22d3ee;font:13px/1.55 Consolas,monospace;white-space:pre;overflow-x:auto}"
        + "li{margin:4px 0}figure{margin:16px 0}img{max-width:100%;border:1px solid #3a2224;border-radius:6px}figcaption{color:#a89e9c;font-size:13px}";

    private static readonly Assembly Program = Assembly.GetExecutingAssembly();

    public static IReadOnlyList<DocumentCategory> All()
    {
        var files = Program.GetManifestResourceNames().Order(StringComparer.Ordinal).ToList();
        return Categories
            .Select(category => new DocumentCategory(category.Id, category.Title,
                files.Where(file => Key(file).StartsWith($"docs/{category.Id}/", StringComparison.Ordinal)).Select(Read).ToList()))
            .ToList();
    }

    private static string Key(string resource) => resource.Replace('\\', '/');

    private static Document Read(string resource)
    {
        var body = Text(resource);
        var title = WebUtility.HtmlDecode(Regex.Match(body, "<h1>(.*?)</h1>").Groups[1].Value);
        return new Document(Path.GetFileNameWithoutExtension(Key(resource)), title, () => Page(title, body));
    }

    private static string Text(string resource)
    {
        using var stream = Program.GetManifestResourceStream(resource)!;
        return new StreamReader(stream).ReadToEnd();
    }

    private static string Page(string title, string body)
    {
        body = body.Replace("<!--security-->", SecurityChecks()).Replace("<!--debloat-->", DebloatList());
        body = Regex.Replace(body, "src=\"img:([a-z]+)\"", match => $"src=\"data:image/png;base64,{Picture(match.Groups[1].Value)}\"");

        return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">"
            + "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src data:\">"
            + $"<title>{Encode(title)}</title><style>{Style}</style></head><body>{body}</body></html>";
    }

    private static string Picture(string name)
    {
        using var stream = Program.GetManifestResourceStream($"docs-img.{name}.png")
            ?? throw new InvalidOperationException($"The picture {name} is missing from this build.");
        var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return Convert.ToBase64String(bytes.ToArray());
    }

    private static string SecurityChecks()
    {
        var html = new StringBuilder();
        foreach (var scan in VitalsCatalog.GetSection(SectionKey.Security).Symptoms.Where(symptom => symptom.Id != "scanall"))
        {
            html.Append($"<h2>{Encode(scan.Title)}</h2><p>{Encode(scan.Subtitle)}</p>");
            foreach (var check in scan.Checks)
                html.Append($"<p><b>{Encode(check.Label)}</b><br>{Encode(check.FixInfoText ?? "If this needs attention, a button beside it updates the definitions.")}</p>");
        }
        return html.ToString();
    }

    private static string DebloatList()
    {
        var html = new StringBuilder("<div class=\"wrap\"><table><tr><th>Item</th><th>What it is</th><th>What you lose</th></tr>");
        foreach (var item in DebloatCatalog.Items)
            html.Append($"<tr><td>{Encode(item.Name)}</td><td>{Encode(item.Description)}</td><td>{Encode(item.WhatYouLose)}</td></tr>");
        return html.Append("</table></div>").ToString();
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
