namespace RoninVitals.Models;

public sealed class Symptom
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public bool IsCatchAll { get; init; }

    /// <summary>The report this card writes after a run, under this title (for example "Security report"). Opens by itself and can be shown again from the card.</summary>
    public string? ReportTitle { get; init; }
    public required IReadOnlyList<CheckDefinition> Checks { get; init; }
}
