namespace RoninVitals.Models;

public enum CheckStatus
{
    Pending,
    Running,
    Pass,
    Warn,
    Bad,
    /// <summary>The check could not run or could not read what it needed, so it says nothing either way. Never counts as a pass.</summary>
    NotChecked
}
