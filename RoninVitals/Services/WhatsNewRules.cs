namespace RoninVitals.Services;

/// <summary>What the "What's new" screen shows, and the page on GitHub with the same notes.</summary>
public sealed record WhatsNewContent(Version Version, string Notes, string PageUrl);

/// <summary>When to show the "What's new" screen, and which links in the notes may be opened. Pure, so it can be tested on its own.</summary>
public static class WhatsNewRules
{
    public const int MaxNotesLength = 60_000;

    /// <summary>
    /// The notes are shown once per version. A first run with nothing remembered counts as news too, so a fresh install sees them,
    /// and so does the first version to have the screen.
    /// </summary>
    public static bool ShouldShow(Version current, Version? lastShown) =>
        lastShown is null || AppUpdateRules.Normalize(lastShown) < AppUpdateRules.Normalize(current);

    public static string TrimNotes(string notes) =>
        notes.Length <= MaxNotesLength ? notes : notes[..MaxNotesLength] + "\n\n\u2026";

    /// <summary>Only this project's own GitHub pages open from the notes; any other address is shown as text.</summary>
    public static bool IsOpenableLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var address)
        && address.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(address.UserInfo)
        && address.Host is "github.com" or "www.github.com";
}
