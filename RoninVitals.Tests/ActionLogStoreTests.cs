using System.IO;
using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public sealed class ActionLogStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vitals-log-" + Guid.NewGuid().ToString("N")[..8]);
    private string LogPath => Path.Combine(_folder, "nested", "action-log.jsonl");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static ActionLogEntry Entry(string description, string note = "Restore point made.", DateTime? timestamp = null) => new()
    {
        Description = description, Note = note, Timestamp = timestamp ?? new DateTime(2026, 12, 12, 15, 41, 0, DateTimeKind.Local),
    };

    [Fact]
    public void AnEntryComesBackWithTheSameTextAndTime()
    {
        var store = new ActionLogStore(LogPath);
        var original = Entry("Cleared temporary files", "A restore point was made.\nSecond line, with \"quotes\" and unicode: caf\u00e9.");

        Assert.True(store.Append(original));
        var loaded = Assert.Single(new ActionLogStore(LogPath).LoadRecent());

        Assert.Equal(original.Description, loaded.Description);
        Assert.Equal(original.Note, loaded.Note);
        Assert.Equal(original.Timestamp, loaded.Timestamp);
    }

    [Fact]
    public void EntriesComeBackOldestFirstAcrossSeveralWrites()
    {
        var store = new ActionLogStore(LogPath);
        store.Append(Entry("first"));
        store.Append(Entry("second"));
        store.Append(Entry("third"));

        Assert.Equal(["first", "second", "third"], new ActionLogStore(LogPath).LoadRecent().Select(entry => entry.Description));
    }

    [Fact]
    public void AnEarlierEntryCanNeverBeUndone()
    {
        var store = new ActionLogStore(LogPath);
        store.Append(new ActionLogEntry { Description = "Did a thing", Note = "x", Timestamp = DateTime.Now, UndoAction = () => Task.FromResult(true) });

        Assert.False(Assert.Single(new ActionLogStore(LogPath).LoadRecent()).CanUndo);
    }

    [Fact]
    public void ALogThatDoesNotExistYetIsEmpty() =>
        Assert.Empty(new ActionLogStore(LogPath).LoadRecent());

    [Fact]
    public void LinesThatCannotBeReadAreSkippedAndTheRestAreKept()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        var store = new ActionLogStore(LogPath);
        store.Append(Entry("good one"));
        File.AppendAllText(LogPath, "not json at all\n\n{\"Timestamp\":\"2026-12-12T10:00:00+00:00\"}\n");
        store.Append(Entry("good two"));

        Assert.Equal(["good one", "good two"], new ActionLogStore(LogPath).LoadRecent().Select(entry => entry.Description));
    }

    [Fact]
    public void OnlyTheNewestEntriesAreKeptAndTheFileIsTrimmedToMatch()
    {
        var store = new ActionLogStore(LogPath, maxEntriesKept: 3);
        for (var number = 1; number <= 5; number++) store.Append(Entry($"entry {number}"));

        var kept = store.LoadRecent();

        Assert.Equal(["entry 3", "entry 4", "entry 5"], kept.Select(entry => entry.Description));
        Assert.Equal(3, File.ReadAllLines(LogPath).Length);
    }

    [Fact]
    public void AVeryLongNoteIsShortenedSoTheLogStaysSmall()
    {
        var store = new ActionLogStore(LogPath);
        store.Append(Entry("Ran a command", new string('x', 50_000)));

        var note = Assert.Single(store.LoadRecent()).Note;

        Assert.Equal(ActionLogStore.MaxNoteLength, note.Length);
        Assert.EndsWith("\u2026", note);
    }

    [Fact]
    public void ALogThatCannotBeWrittenNeverThrowsAndSavingJustReportsFalse()
    {
        Directory.CreateDirectory(LogPath); // a folder where the file should be
        var store = new ActionLogStore(LogPath);

        Assert.False(store.Append(Entry("anything")));
        Assert.Empty(store.LoadRecent());
    }

    [Fact]
    public async Task EntriesWrittenAtTheSameTimeAreAllKept()
    {
        var store = new ActionLogStore(LogPath);

        await Task.WhenAll(Enumerable.Range(1, 40).Select(number => Task.Run(() => store.Append(Entry($"entry {number}")))));

        Assert.Equal(40, store.LoadRecent().Count);
    }
}
