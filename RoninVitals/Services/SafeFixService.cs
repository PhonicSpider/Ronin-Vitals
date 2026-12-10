using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>One change within a batch, or on its own. ExtraNote is added to its line in the action log.</summary>
internal sealed record FixStep(string Description, Func<Task<bool>> Apply)
{
    public Func<Task<bool>>? Undo { get; init; }
    public string? ExtraNote { get; init; }
}

/// <summary>What happened to a batch. Steps is empty when no checkpoint could be made.</summary>
internal sealed record BatchOutcome(bool CheckpointCreated, string CheckpointMessage, IReadOnlyList<FixOutcome> Steps);

/// <summary>
/// The single path every real fix goes through - ties restore-point creation, the fix itself,
/// and the action log together per the brief's safety architecture. A confirmation-required
/// fix that can't get a restore point does not run: refusing to act beats acting without a
/// safety net. Safe-auto-fix tier skips the restore point entirely (already whitelisted as
/// reversible/harmless on their own).
/// </summary>
public static class SafeFixService
{
    private const string NoCheckpointNeeded = "Not needed for this fix.";

    public static async Task<FixOutcome> ApplyAsync(
        string description,
        FixTier tier,
        Func<Task<bool>> apply,
        Func<Task<bool>>? undo = null)
    {
        var restorePointNote = NoCheckpointNeeded;

        if (tier == FixTier.ConfirmationRequired)
        {
            var restorePoint = await RestorePointService.CreateRestorePointAsync(description);
            restorePointNote = restorePoint.Message;

            if (!restorePoint.Succeeded)
            {
                return new FixOutcome(false,
                    $"Didn't make this change - couldn't create a safety checkpoint first. {restorePoint.Message}");
            }
        }

        return await RunStepAsync(new FixStep(description, apply) { Undo = undo }, ActionLogService.Record, restorePointNote);
    }

    /// <summary>
    /// Several confirmation-required changes the person approved together: one restore point covers them
    /// all, and one failing change doesn't stop the others.
    /// </summary>
    internal static async Task<BatchOutcome> ApplyBatchAsync(
        string checkpointDescription,
        IReadOnlyList<FixStep> steps,
        Func<string, Task<RestorePointResult>> createRestorePoint,
        Action<ActionLogEntry> record)
    {
        var restorePoint = await createRestorePoint(checkpointDescription);
        if (!restorePoint.Succeeded) return new BatchOutcome(false, restorePoint.Message, []);

        var outcomes = new List<FixOutcome>();
        foreach (var step in steps)
            outcomes.Add(await RunStepAsync(step, record, restorePoint.Message));

        return new BatchOutcome(true, restorePoint.Message, outcomes);
    }

    /// <summary>Runs one change and logs it if it worked. Any restore point is the caller's job.</summary>
    internal static async Task<FixOutcome> RunStepAsync(FixStep step, Action<ActionLogEntry> record, string restorePointNote = NoCheckpointNeeded)
    {
        bool applied;
        try
        {
            applied = await step.Apply();
        }
        catch (FixDeclinedException exception)
        {
            return new FixOutcome(false, exception.Message);
        }
        catch (Exception exception)
        {
            return new FixOutcome(false, $"Something went wrong applying the fix: {exception.Message}");
        }

        if (!applied)
            return new FixOutcome(false, "The fix didn't complete successfully.");

        record(new ActionLogEntry
        {
            Description = step.Description,
            Timestamp = DateTime.Now,
            Note = step.ExtraNote is null ? restorePointNote : $"{restorePointNote} {step.ExtraNote}",
            UndoAction = step.Undo,
        });

        return new FixOutcome(true, "Done.");
    }
}
