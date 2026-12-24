namespace RoninVitals.Analyzer.Tools;

/// <summary>
/// One line in a result list: a name, how much it is, and a second line about it. <see cref="Node"/> is what picking the row points
/// at in the tree, or null when there is nothing to point at.
/// </summary>
public sealed record ItemRow(DiskNode? Node, string Name, string Amount, string Detail)
{
    /// <summary>The whole row as one phrase for a screen reader.</summary>
    public string AutomationName => $"{Name}, {Amount}, {Detail}";

    internal static string Counted(int count, string one, string many) =>
        $"{count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} {(count == 1 ? one : many)}";
}
