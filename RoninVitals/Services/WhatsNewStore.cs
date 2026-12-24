using System.IO;
using System.Text.Json;

namespace RoninVitals.Services;

/// <summary>
/// Remembers, in a small file on this PC, which version's notes were last shown. It never throws: a file that can't be read or
/// written only means the notes may show again, or not at all.
/// </summary>
public sealed class WhatsNewStore(string path)
{
    private readonly object _fileLock = new();

    /// <summary>Raised when the file's layout changes, so an older copy leaves a newer file alone.</summary>
    private const int Format = 1;

    private sealed record SavedState(string? LastShown, int Format = WhatsNewStore.Format);

    private bool IsFromANewerVersion()
    {
        try
        {
            return File.Exists(path) && JsonSerializer.Deserialize<SavedState>(File.ReadAllText(path)) is { Format: > Format };
        }
        catch (JsonException)
        {
            return false; // a damaged file may be replaced
        }
    }

    /// <summary>Beside the action log, machine-wide: the program is the same for everyone who uses this PC.</summary>
    public static WhatsNewStore ForThisPc() => new(PortableCopy.Place(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Ronin Vitals", "whats-new.json"), "whats-new.json"));

    /// <summary>The last version whose notes were dealt with, or null when none was.</summary>
    public Version? LastShown()
    {
        lock (_fileLock)
        {
            try
            {
                var saved = File.Exists(path) ? JsonSerializer.Deserialize<SavedState>(File.ReadAllText(path)) : null;
                return saved is { Format: > Format } ? null : AppUpdateRules.ParseVersion(saved?.LastShown);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }
    }

    public bool MarkShown(Version version)
    {
        lock (_fileLock)
        {
            try
            {
                if (IsFromANewerVersion()) return false;

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(new SavedState(AppUpdateRules.TagFor(version).TrimStart('v'))));
                File.Move(temporary, path, overwrite: true);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
