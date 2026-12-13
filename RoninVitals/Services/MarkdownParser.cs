using System.Text;
using System.Text.RegularExpressions;

namespace RoninVitals.Services;

[Flags]
public enum InlineStyle { Plain = 0, Bold = 1, Italic = 2, Code = 4 }

/// <summary>A stretch of text with one style. LinkUrl is set when the text is a link.</summary>
public sealed record InlineRun(string Text, InlineStyle Style = InlineStyle.Plain, string? LinkUrl = null);

public abstract record MarkdownBlock;
public sealed record HeadingBlock(int Level, IReadOnlyList<InlineRun> Content) : MarkdownBlock;
public sealed record ParagraphBlock(IReadOnlyList<InlineRun> Content) : MarkdownBlock;
public sealed record ListItemBlock(string Marker, int Depth, IReadOnlyList<InlineRun> Content) : MarkdownBlock;
public sealed record CodeBlock(string Text) : MarkdownBlock;
public sealed record RuleBlock : MarkdownBlock;

/// <summary>
/// Reads the part of Markdown that GitHub release notes use: headings, paragraphs, bullet and numbered lists, code, links, bold,
/// italics, rules and simple tables. Anything else is shown as the plain text it is. HTML is never interpreted. Pure, so it can be tested
/// on sample notes.
/// </summary>
public static partial class MarkdownParser
{
    public const int MaxLength = 40_000;
    private const int MaxNesting = 4;
    private const int MaxListDepth = 4;
    private const int MaxEmphasisMarkers = 3;

    /// <summary>How far ahead a mark looks for its partner. Keeps odd or hostile text from making the parser slow.</summary>
    private const int MaxSpanLength = 1_000;

    [GeneratedRegex(@"^(#{1,6})\s+(.*?)(?:\s+#+)?\s*$")]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlCommentPattern();

    [GeneratedRegex(@"^\s*(?:[-*_]\s*){3,}$")]
    private static partial Regex RulePattern();

    [GeneratedRegex(@"^(\s*)([-*+]|\d{1,9}[.)])\s+(.*)$")]
    private static partial Regex ListItemPattern();

    [GeneratedRegex(@"^\s*\|?\s*:?-{1,}:?\s*(\|\s*:?-{1,}:?\s*)*\|?\s*$")]
    private static partial Regex TableSeparatorPattern();

    public static IReadOnlyList<MarkdownBlock> Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return [];

        var text = HtmlCommentPattern().Replace(markdown.Replace("\r\n", "\n").Replace('\r', '\n'), string.Empty);
        if (text.Length > MaxLength) text = text[..MaxLength] + "\n\n\u2026";

        var reader = new Reader();
        foreach (var line in text.Split('\n')) reader.Add(line);
        return reader.Finish();
    }

    /// <summary>Builds the blocks line by line, holding the paragraph, list item, code and table being collected.</summary>
    private sealed class Reader
    {
        private readonly List<MarkdownBlock> _blocks = [];
        private readonly List<string> _paragraph = [];
        private readonly List<string> _tableRows = [];
        private readonly StringBuilder _code = new();
        private string? _fence;
        private (string Marker, int Depth)? _itemStart;
        private readonly List<string> _itemLines = [];

        public void Add(string line)
        {
            if (_fence is not null) { ReadCodeLine(line); return; }

            var trimmed = line.Trim();
            if (trimmed.Length == 0) { EndText(); EndTable(); return; }

            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                EndText(); EndTable();
                _fence = trimmed[..3];
                return;
            }

            if (trimmed.StartsWith('|')) { EndText(); _tableRows.Add(trimmed); return; }
            EndTable();

            if (HeadingPattern().Match(trimmed) is { Success: true } heading)
            {
                EndText();
                _blocks.Add(new HeadingBlock(heading.Groups[1].Length, ParseInlines(heading.Groups[2].Value)));
                return;
            }

            if (RulePattern().IsMatch(trimmed)) { EndText(); _blocks.Add(new RuleBlock()); return; }

            if (ListItemPattern().Match(line.Replace("\t", "    ")) is { Success: true } item)
            {
                EndText();
                var marker = char.IsDigit(item.Groups[2].Value[0]) ? item.Groups[2].Value.TrimEnd(')', '.') + "." : "\u2022";
                var depth = Math.Min(item.Groups[1].Length / 2, MaxListDepth);
                _itemStart = (depth > 0 && marker == "\u2022" ? "\u25E6" : marker, depth);
                _itemLines.Add(item.Groups[3].Value);
                return;
            }

            var content = trimmed.StartsWith('>') ? trimmed.TrimStart('>').TrimStart() : trimmed;
            if (_itemStart is not null) _itemLines.Add(content);
            else _paragraph.Add(content);
        }

        public IReadOnlyList<MarkdownBlock> Finish()
        {
            if (_fence is not null) EndCode();
            EndText();
            EndTable();
            return _blocks;
        }

        private void ReadCodeLine(string line)
        {
            if (line.Trim().StartsWith(_fence!, StringComparison.Ordinal)) { EndCode(); return; }
            _code.Append(line).Append('\n');
        }

        private void EndCode()
        {
            _blocks.Add(new CodeBlock(_code.ToString().TrimEnd('\n')));
            _code.Clear();
            _fence = null;
        }

        private void EndText()
        {
            if (_paragraph.Count > 0)
            {
                _blocks.Add(new ParagraphBlock(ParseInlines(string.Join(' ', _paragraph))));
                _paragraph.Clear();
            }
            if (_itemStart is { } start)
            {
                _blocks.Add(new ListItemBlock(start.Marker, start.Depth, ParseInlines(string.Join(' ', _itemLines))));
                _itemStart = null;
                _itemLines.Clear();
            }
        }

        /// <summary>A table is shown as plain lines, one per row, with the header rule dropped.</summary>
        private void EndTable()
        {
            if (_tableRows.Count == 0) return;

            var rows = _tableRows
                .Where(row => !TableSeparatorPattern().IsMatch(row))
                .Select(row => string.Join("  |  ", row.Trim('|').Split('|').Select(cell => cell.Trim())));
            _blocks.Add(new CodeBlock(string.Join('\n', rows)));
            _tableRows.Clear();
        }
    }

    // ── Inline text ─────────────────────────────────────────────────────────────────────────

    public static IReadOnlyList<InlineRun> ParseInlines(string text)
    {
        var runs = new List<InlineRun>();
        ReadInlines(text, InlineStyle.Plain, null, 0, runs);
        return runs;
    }

    private static void ReadInlines(string text, InlineStyle style, string? linkUrl, int nesting, List<InlineRun> runs)
    {
        var plain = new StringBuilder();
        void FlushPlain()
        {
            if (plain.Length == 0) return;
            runs.Add(new InlineRun(plain.ToString(), style, linkUrl));
            plain.Clear();
        }

        var position = 0;
        while (position < text.Length)
        {
            var character = text[position];

            if (character == '\\' && position + 1 < text.Length && IsEscapable(text[position + 1]))
            {
                plain.Append(text[position + 1]);
                position += 2;
                continue;
            }

            if (character == '`' && TryReadCode(text, position, out var code, out var afterCode))
            {
                FlushPlain();
                runs.Add(new InlineRun(code, style | InlineStyle.Code, linkUrl));
                position = afterCode;
                continue;
            }

            var isImage = character == '!' && position + 1 < text.Length && text[position + 1] == '[';
            if ((character == '[' || isImage) && TryReadLink(text, isImage ? position + 1 : position, out var label, out var url, out var afterLink))
            {
                FlushPlain();
                if (isImage) ReadInlines(label, style, linkUrl, nesting + 1, runs); // an image is shown as its description
                else if (nesting < MaxNesting) ReadInlines(label, style, url, nesting + 1, runs);
                else runs.Add(new InlineRun(label, style, url));
                position = afterLink;
                continue;
            }

            if (character == '<' && TryReadAutoLink(text, position, out var autoUrl, out var afterAutoLink))
            {
                FlushPlain();
                runs.Add(new InlineRun(autoUrl, style, autoUrl));
                position = afterAutoLink;
                continue;
            }

            if (IsBareLinkStart(text, position, plain, out var bareUrl))
            {
                FlushPlain();
                runs.Add(new InlineRun(bareUrl, style, bareUrl));
                position += bareUrl.Length;
                continue;
            }

            if ((character == '*' || character == '_') && nesting < MaxNesting
                && TryReadEmphasis(text, position, character, out var inner, out var emphasis, out var afterEmphasis))
            {
                FlushPlain();
                ReadInlines(inner, style | emphasis, linkUrl, nesting + 1, runs);
                position = afterEmphasis;
                continue;
            }

            plain.Append(character);
            position++;
        }
        FlushPlain();
    }

    /// <summary>Finds the text at or after a position, but only within MaxSpanLength of where the span began (the start, unless given).</summary>
    private static int IndexOfWithinSpan(string text, string value, int from, int? spanStart = null)
    {
        var limit = Math.Min(text.Length, (spanStart ?? from) + MaxSpanLength);
        return from >= limit ? -1 : text.IndexOf(value, from, limit - from, StringComparison.Ordinal);
    }

    private static bool IsEscapable(char character) => char.IsPunctuation(character) || char.IsSymbol(character);

    private static bool TryReadCode(string text, int start, out string code, out int after)
    {
        var tickCount = 1;
        while (start + tickCount < text.Length && text[start + tickCount] == '`') tickCount++;

        var closing = IndexOfWithinSpan(text, new string('`', tickCount), start + tickCount);
        if (closing < 0) { code = string.Empty; after = start; return false; }

        code = text[(start + tickCount)..closing];
        if (code.Length > 1 && code[0] == ' ' && code[^1] == ' ') code = code[1..^1];
        after = closing + tickCount;
        return true;
    }

    /// <summary>"[label](address)", with an optional "title" after the address, which is dropped.</summary>
    private static bool TryReadLink(string text, int openBracket, out string label, out string url, out int after)
    {
        label = url = string.Empty;
        after = openBracket;

        var closeBracket = FindClosingBracket(text, openBracket);
        if (closeBracket < 0 || closeBracket + 1 >= text.Length || text[closeBracket + 1] != '(') return false;

        var closeParen = IndexOfWithinSpan(text, ")", closeBracket + 2);
        if (closeParen < 0) return false;

        var target = text[(closeBracket + 2)..closeParen].Trim();
        var space = target.IndexOf(' ');
        url = (space < 0 ? target : target[..space]).Trim('<', '>');
        label = text[(openBracket + 1)..closeBracket];
        after = closeParen + 1;
        return label.Length > 0 && url.Length > 0;
    }

    private static int FindClosingBracket(string text, int openBracket)
    {
        var depth = 0;
        var limit = Math.Min(text.Length, openBracket + MaxSpanLength);
        for (var index = openBracket; index < limit; index++)
        {
            if (text[index] == '\\') { index++; continue; }
            if (text[index] == '[') depth++;
            else if (text[index] == ']' && --depth == 0) return index;
        }
        return -1;
    }

    private static bool TryReadAutoLink(string text, int start, out string url, out int after)
    {
        url = string.Empty;
        after = start;
        var close = IndexOfWithinSpan(text, ">", start + 1);
        if (close < 0) return false;

        var candidate = text[(start + 1)..close];
        if (!candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return false;
        if (candidate.Any(char.IsWhiteSpace)) return false;

        url = candidate;
        after = close + 1;
        return true;
    }

    /// <summary>GitHub turns a bare web address into a link, so this does too, leaving off trailing punctuation.</summary>
    private static bool IsBareLinkStart(string text, int position, StringBuilder plainBefore, out string url)
    {
        url = string.Empty;
        if (!MatchesAt(text, position, "https://") && !MatchesAt(text, position, "http://")) return false;
        if (plainBefore.Length > 0 && char.IsLetterOrDigit(plainBefore[^1])) return false;

        var end = position;
        while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '<' && text[end] != '>') end++;

        var candidate = text[position..end].TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '\'', '"');
        if (candidate.Length <= "https://".Length) return false;

        url = candidate;
        return true;
    }

    private static bool MatchesAt(string text, int position, string expected) =>
        string.CompareOrdinal(text, position, expected, 0, expected.Length) == 0;

    /// <summary>Bold (** or __) and italic (* or _). A marker only opens or closes next to text, and an underscore inside a word is just an underscore.</summary>
    private static bool TryReadEmphasis(string text, int start, char marker, out string inner, out InlineStyle style, out int after)
    {
        inner = string.Empty;
        style = InlineStyle.Plain;
        after = start;

        var length = 1;
        while (length < MaxEmphasisMarkers && start + length < text.Length && text[start + length] == marker) length++;
        var openEnd = start + length;
        if (openEnd >= text.Length || char.IsWhiteSpace(text[openEnd])) return false;
        if (marker == '_' && start > 0 && char.IsLetterOrDigit(text[start - 1])) return false;

        var markerText = new string(marker, length);
        var search = openEnd;
        while (true)
        {
            var close = IndexOfWithinSpan(text, markerText, search, openEnd);
            if (close < 0) return false;

            var runsIntoLongerMarker = length == 1 && close + 1 < text.Length && text[close + 1] == marker;
            var followedByWordCharacter = marker == '_' && close + length < text.Length && char.IsLetterOrDigit(text[close + length]);
            if (close > openEnd && !char.IsWhiteSpace(text[close - 1]) && !runsIntoLongerMarker && !followedByWordCharacter)
            {
                inner = text[openEnd..close];
                style = length switch { 3 => InlineStyle.Bold | InlineStyle.Italic, 2 => InlineStyle.Bold, _ => InlineStyle.Italic };
                after = close + length;
                return true;
            }

            search = runsIntoLongerMarker ? close + 2 : close + 1;
        }
    }
}
