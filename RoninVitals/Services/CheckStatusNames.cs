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
}
