using System.Collections.ObjectModel;
using System.Windows;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Plain-language log of every fix the app has applied - what was done, when, and whether/how it can be undone. Once
/// <see cref="StartSaving"/> is called, earlier sessions' entries are loaded and every new one is saved (see
/// <see cref="ActionLogStore"/>); until then it is memory only, which is how tests use it. Static like the other
/// catalog/diagnostics services in this codebase, since it needs to be reachable from deep in the check/fix view-model
/// tree without threading a reference all the way down.
/// </summary>
public static class ActionLogService
{
    public static ObservableCollection<ActionLogEntry> Entries { get; } = new();

    private static ActionLogStore? _store;

    /// <summary>Loads what earlier sessions logged (newest first, none of it undoable) and saves everything logged from now on.</summary>
    internal static void StartSaving(ActionLogStore store)
    {
        _store = store;
        foreach (var earlier in store.LoadRecent()) Entries.Insert(0, earlier);
    }

    /// <summary>Records an entry. Marshals onto the UI thread so callers on a background thread (fix delegates) can call this safely.</summary>
    public static void Record(ActionLogEntry entry)
    {
        entry.HideUndoWhenWindowEnds();
        _store?.Append(entry);

        // No application means no window to show the log in (a test, or the app shutting down): keep the entry anyway.
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Entries.Insert(0, entry);
        }
        else
        {
            dispatcher.Invoke(() => Entries.Insert(0, entry));
        }
    }
}
