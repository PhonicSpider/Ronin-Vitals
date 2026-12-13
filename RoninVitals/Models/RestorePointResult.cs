namespace RoninVitals.Models;

public enum RestorePointOutcome
{
    Created,
    SystemRestoreDisabled,
    Throttled,
    ElevationDeclined,
    Failed
}

public sealed record RestorePointResult(RestorePointOutcome Outcome, string Message)
{
    /// <summary>
    /// A restore point covers the change: one made just now, or, when Windows skipped making a new one because it
    /// made one recently, that recent one.
    /// </summary>
    public bool Succeeded => Outcome is RestorePointOutcome.Created or RestorePointOutcome.Throttled;
}
