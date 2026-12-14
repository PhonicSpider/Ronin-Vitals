using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>The words for a check's status, for places where an icon alone says nothing (screen readers).</summary>
public static class CheckStatusNames
{
    public static string For(CheckStatus status) => status switch
    {
        CheckStatus.Pass => "Passed",
        CheckStatus.Warn => "Needs a look",
        CheckStatus.Bad => "Problem found",
        CheckStatus.Running => "Checking",
        CheckStatus.NotChecked => "Not checked",
        _ => "Waiting",
    };

    /// <summary>A check read as one sentence, such as "Passed: Checking disk activity. Disk activity is normal."</summary>
    public static string Describe(CheckStatus status, string label, string resultText) =>
        string.IsNullOrWhiteSpace(resultText) ? $"{For(status)}: {label}" : $"{For(status)}: {label}. {resultText}";
}
