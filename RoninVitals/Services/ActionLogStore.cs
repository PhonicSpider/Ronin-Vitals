using System.IO;
using System.Text;
using System.Text.Json;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Keeps the action log between sessions: one line of JSON per entry in a file on this PC (JSON Lines), so a technician can see what
/// was changed here before. It can never get in the way of a fix, because every failure is swallowed and the entry stays on screen.
/// Undo is not saved: a fix can only be undone in the session that made it.
/// </summary>
internal sealed class ActionLogStore(string path, int maxEntriesKept = ActionLogStore.DefaultMaxEntriesKept, string? ownPath = null)
{
    internal const int DefaultMaxEntriesKept = 500;
    internal const int MaxDescriptionLength = 500;
    internal const int MaxNoteLength = 2000;

    /// <summary>Raised when a line's layout changes, so an older copy doesn't trim away what it can't read.</summary>
    private const int Format = 1;

    private readonly object _writeLock = new();

    private sealed record SavedEntry(DateTimeOffset Timestamp, string Description, string Note, int Format = ActionLogStore.Format);

    /// <summary>The usual place: machine-wide, so the history belongs to the PC and not to whichever administrator ran Vitals.</summary>
    /// <remarks>
    /// A log made by an administrator can't be added to by a normal user, so their entries go to a file of their own, and both are read.
    /// </remarks>
    public static ActionLogStore ForThisPc() => new(
        PortableCopy.Place(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Ronin Vitals", "action-log.jsonl"), "action-log.jsonl"),
        ownPath: PortableCopy.Place(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ronin Vitals", "action-log.jsonl"), "action-log.jsonl"));

    /// <summary>The most recent entries, oldest first. Lines that can't be read are skipped. Also trims the file to the entries worth keeping.</summary>
    public IReadOnlyList<ActionLogEntry> LoadRecent()
    {
        var shared = LoadFrom(path);
        if (ownPath is null || ownPath == path) return shared;

        return shared.Concat(LoadFrom(ownPath)).OrderBy(entry => entry.Timestamp).TakeLast(maxEntriesKept).ToList();
    }

    private IReadOnlyList<ActionLogEntry> LoadFrom(string path)
    {
        lock (_writeLock)
        {
            try
            {
                if (!File.Exists(path)) return [];

                var lines = File.ReadLines(path, Encoding.UTF8).ToList();
                var saved = lines.Select(TryParse).OfType<SavedEntry>().ToList();
                if (saved.Count > maxEntriesKept)
                {
                    saved = saved.TakeLast(maxEntriesKept).ToList();
                    if (!lines.Any(IsFromANewerVersion)) TryRewrite(path, saved);
                }
                return saved.Select(ToEntry).ToList();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    /// <summary>Adds one entry to the end of the file. Returns false when it couldn't be saved.</summary>
    public bool Append(ActionLogEntry entry)
    {
        var line = JsonSerializer.Serialize(new SavedEntry(new DateTimeOffset(entry.Timestamp), Shorten(entry.Description, MaxDescriptionLength), Shorten(entry.Note, MaxNoteLength)));

        return AppendTo(path, line) || (ownPath is not null && ownPath != path && AppendTo(ownPath, line));
    }

    private bool AppendTo(string path, string line)
    {
        lock (_writeLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                var bytes = Encoding.UTF8.GetBytes(line + "\n");
                file.Write(bytes, 0, bytes.Length);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>Trimming is housekeeping: a log this user may only read is still shown.</summary>
    private static void TryRewrite(string path, IEnumerable<SavedEntry> entries)
    {
        try
        {
            var temporary = path + ".tmp";
            File.WriteAllLines(temporary, entries.Select(entry => JsonSerializer.Serialize(entry)), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record SavedFormat(int Format);

    private static bool IsFromANewerVersion(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<SavedFormat>(line) is { Format: > Format };
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static SavedEntry? TryParse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try
        {
            var saved = JsonSerializer.Deserialize<SavedEntry>(line);
            return saved is { Description: not null, Note: not null } ? saved : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ActionLogEntry ToEntry(SavedEntry saved) => new()
    {
        Description = saved.Description,
        Timestamp = saved.Timestamp.LocalDateTime,
        Note = saved.Note,
    };

    private static string Shorten(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 1)] + "\u2026";
}
