using System.Net.Http;
using System.Text.Json;

namespace RoninVitals.Services;

/// <summary>
/// Works out what the "What's new" screen should show for the running version: nothing when its notes were already shown, otherwise
/// the release's notes. The start-up update check often already has them; if not, they are fetched from GitHub. A version is shown
/// at most once. It is remembered as dealt with once GitHub has answered (even when that release has no notes), but not when nothing
/// could be asked or the answer never came, so an offline start is tried again next time.
/// </summary>
public sealed class WhatsNewFlow(WhatsNewStore store, Func<Version, CancellationToken, Task<string?>> fetchNotes)
{
    /// <param name="notesAlreadyFetched">The running version's notes, when the update check already received them.</param>
    /// <param name="mayUseNetwork">False when the person has switched the update check off, so nothing new is requested.</param>
    public async Task<WhatsNewContent?> PrepareAsync(Version current, string? notesAlreadyFetched, bool mayUseNetwork, CancellationToken cancellationToken)
    {
        if (!WhatsNewRules.ShouldShow(current, store.LastShown())) return null;

        var notes = notesAlreadyFetched;
        if (string.IsNullOrWhiteSpace(notes))
        {
            if (!mayUseNetwork) return null;

            var fetched = await TryFetchAsync(current, cancellationToken);
            if (!fetched.Answered) return null;
            notes = fetched.Notes;
        }

        store.MarkShown(current);
        return string.IsNullOrWhiteSpace(notes)
            ? null
            : new WhatsNewContent(current, WhatsNewRules.TrimNotes(notes), AppUpdateRules.ReleasePageFor(current));
    }

    private readonly record struct FetchOutcome(bool Answered, string? Notes);

    private async Task<FetchOutcome> TryFetchAsync(Version version, CancellationToken cancellationToken)
    {
        try
        {
            return new FetchOutcome(true, await fetchNotes(version, cancellationToken));
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException)
        {
            return new FetchOutcome(false, null); // offline, or GitHub is slow or erroring: try again next start
        }
    }
}
