using RoninVitals.Models;

namespace RoninVitals.Tests;

public class ActionLogEntryTests
{
    private static ActionLogEntry MakeEntry(Func<Task<bool>>? undoAction = null, DateTime? timestamp = null, TimeSpan? undoWindow = null) => new()
    {
        Description = "Test fix",
        Timestamp = timestamp ?? DateTime.Now,
        Note = "Not needed for this fix.",
        UndoAction = undoAction,
        UndoWindow = undoWindow ?? TimeSpan.FromMinutes(15),
    };

    // ── CanUndo ──────────────────────────────────────────────────────────────

    [Fact]
    public void CanUndo_TrueWhenUndoActionSetAndWithinWindow()
        => Assert.True(MakeEntry(undoAction: () => Task.FromResult(true)).CanUndo);

    [Fact]
    public void CanUndo_FalseWhenNoUndoAction()
        => Assert.False(MakeEntry(undoAction: null).CanUndo);

    [Fact]
    public void CanUndo_FalseAfterWindowExpires()
    {
        var entry = MakeEntry(
            undoAction: () => Task.FromResult(true),
            timestamp: DateTime.Now - TimeSpan.FromMinutes(20),
            undoWindow: TimeSpan.FromMinutes(15));

        Assert.False(entry.CanUndo);
    }

    [Fact]
    public void CanUndo_TrueJustInsideWindow()
    {
        var entry = MakeEntry(
            undoAction: () => Task.FromResult(true),
            timestamp: DateTime.Now - TimeSpan.FromMinutes(5),
            undoWindow: TimeSpan.FromMinutes(15));

        Assert.True(entry.CanUndo);
    }

    // ── Window expiry ────────────────────────────────────────────────────────

    [Fact]
    public async Task HideUndoWhenWindowEnds_RaisesCanUndoChangedOnceTheWindowIsOver()
    {
        var entry = MakeEntry(undoAction: () => Task.FromResult(true), undoWindow: TimeSpan.FromMilliseconds(150));
        var windowEnded = new TaskCompletionSource();
        entry.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ActionLogEntry.CanUndo)) windowEnded.TrySetResult();
        };

        Assert.True(entry.CanUndo);
        entry.HideUndoWhenWindowEnds();

        await windowEnded.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The timer can fire a few milliseconds before the wall clock has moved past the window.
        Assert.True(SpinWait.SpinUntil(() => !entry.CanUndo, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void HideUndoWhenWindowEnds_RaisesAtOnceWhenTheWindowIsAlreadyOver()
    {
        var entry = MakeEntry(
            undoAction: () => Task.FromResult(true),
            timestamp: DateTime.Now - TimeSpan.FromMinutes(20));
        var raised = false;
        entry.PropertyChanged += (_, args) => raised |= args.PropertyName == nameof(ActionLogEntry.CanUndo);

        entry.HideUndoWhenWindowEnds();

        Assert.True(raised);
    }

    [Fact]
    public void HideUndoWhenWindowEnds_DoesNothingForAnEntryThatCannotBeUndone()
    {
        var entry = MakeEntry(undoAction: null);
        var raised = false;
        entry.PropertyChanged += (_, _) => raised = true;

        entry.HideUndoWhenWindowEnds();

        Assert.False(raised);
    }

    // ── UndoAsync ────────────────────────────────────────────────────────────

    [Fact]
    public async Task UndoAsync_SetsIsUndoneOnSuccess()
    {
        var entry = MakeEntry(undoAction: () => Task.FromResult(true));

        var result = await entry.UndoAsync();

        Assert.True(result);
        Assert.True(entry.IsUndone);
        Assert.False(entry.UndoFailed);
        Assert.False(entry.CanUndo); // already undone - can't undo twice
    }

    [Fact]
    public async Task UndoAsync_SetsUndoFailedWhenActionReturnsFalse()
    {
        var entry = MakeEntry(undoAction: () => Task.FromResult(false));

        var result = await entry.UndoAsync();

        Assert.False(result);
        Assert.True(entry.UndoFailed);
        Assert.False(entry.IsUndone);
    }

    [Fact]
    public async Task UndoAsync_SetsUndoFailedWhenActionThrows()
    {
        var entry = MakeEntry(undoAction: () => throw new InvalidOperationException("boom"));

        var result = await entry.UndoAsync();

        Assert.False(result);
        Assert.True(entry.UndoFailed);
        Assert.False(entry.IsUndone);
    }

    [Fact]
    public async Task UndoAsync_ReturnsFalseWithoutThrowingWhenCannotUndo()
    {
        var entry = MakeEntry(undoAction: null);

        var result = await entry.UndoAsync();

        Assert.False(result);
        Assert.False(entry.UndoFailed);
        Assert.False(entry.IsUndone);
    }

    // ── TimestampText ────────────────────────────────────────────────────────

    [Fact]
    public void TimestampText_IsJustTheTimeForToday()
    {
        var entry = MakeEntry(timestamp: DateTime.Now);

        Assert.Equal(DateTime.Now.ToString("h:mm tt"), entry.TimestampText);
    }

    [Fact]
    public void TimestampText_IncludesTheDateForAnEarlierDay()
    {
        var earlier = DateTime.Now.Date.AddDays(-3).AddHours(15).AddMinutes(41);

        Assert.Equal(earlier.ToString("MMM d, h:mm tt"), MakeEntry(timestamp: earlier).TimestampText);
    }
}
