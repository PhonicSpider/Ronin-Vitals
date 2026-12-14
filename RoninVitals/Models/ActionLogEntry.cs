using CommunityToolkit.Mvvm.ComponentModel;

namespace RoninVitals.Models;

/// <summary>
/// One applied fix, recorded in plain language with enough state to offer a time-limited
/// undo. See Services/ActionLogService and Services/SafeFixService. Observable so the action
/// log panel's Undo button can react to IsUndone/UndoFailed without a manual UI refresh.
/// </summary>
public sealed partial class ActionLogEntry : ObservableObject
{
    public required string Description { get; init; }
    public required DateTime Timestamp { get; init; }
    /// <summary>Secondary detail line shown under the description - a restore-point confirmation
    /// for a fix entry, or command output for a tech-console entry.</summary>
    public required string Note { get; init; }
    public Func<Task<bool>>? UndoAction { get; init; }
    public TimeSpan UndoWindow { get; init; } = TimeSpan.FromMinutes(15);
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    [ObservableProperty] private bool _isUndone;
    [ObservableProperty] private bool _undoFailed;

    /// <summary>The time as shown in the log: just the time for today, with the date for an earlier day.</summary>
    public string TimestampText
    {
        get
        {
            var now = Clock.GetLocalNow().DateTime;
            return Timestamp.Date == now.Date ? Timestamp.ToString("h:mm tt") : Timestamp.ToString("MMM d, h:mm tt");
        }
    }

    /// <summary>A list item with no name of its own is announced as its class name, so the name comes from here.</summary>
    public override string ToString() => $"{Description}, {TimestampText}";

    public bool CanUndo => UndoAction is not null && !IsUndone && IsInsideUndoWindow;

    private bool IsInsideUndoWindow => Clock.GetLocalNow().DateTime - Timestamp < UndoWindow;

    partial void OnIsUndoneChanged(bool value) => OnPropertyChanged(nameof(CanUndo));

    /// <summary>Tells the Undo button to hide itself the moment the undo window ends, instead of waiting for something else to refresh it.</summary>
    public void HideUndoWhenWindowEnds()
    {
        if (UndoAction is null) return;

        var remaining = Timestamp + UndoWindow - Clock.GetLocalNow().DateTime;
        if (remaining <= TimeSpan.Zero)
        {
            OnPropertyChanged(nameof(CanUndo));
            return;
        }

        _ = Task.Delay(remaining, Clock).ContinueWith(_ => OnPropertyChanged(nameof(CanUndo)), TaskScheduler.Default);
    }

    public async Task<bool> UndoAsync()
    {
        if (!CanUndo) return false;

        try
        {
            var undoSucceeded = await UndoAction!();
            if (undoSucceeded) IsUndone = true;
            else UndoFailed = true;
            return undoSucceeded;
        }
        catch
        {
            UndoFailed = true;
            return false;
        }
    }
}
