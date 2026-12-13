namespace RoninVitals.Services;

/// <summary>The one-line verdicts the app and its reports give, so a check that could not run never reads as a clean result.</summary>
public static class ReportSummaryRules
{
    /// <summary>The verdict at the top of a report.</summary>
    public static string Verdict(int totalChecks, int needLook, int notChecked)
    {
        if (totalChecks == 0) return "No checks were run.";
        if (notChecked == totalChecks) return "None of the checks could be run, so nothing can be said about this PC yet.";

        var notCheckedText = notChecked == 1 ? "1 check could not be run" : $"{notChecked} checks could not be run";
        if (needLook == 0)
        {
            return notChecked == 0
                ? "Everything checked came back clear."
                : $"Nothing wrong was found, but {notCheckedText}, so this is not a full all-clear.";
        }

        var needText = $"{needLook} of {totalChecks} {(totalChecks == 1 ? "check needs" : "checks need")} a look. The highlighted items below say what was found and what to do.";
        return notChecked == 0 ? needText : $"{needText} Also, {notCheckedText}.";
    }

    /// <summary>The line under a finished checklist on screen, and whether it should look like a warning.</summary>
    public static CardSummary CardVerdict(int issues, int notChecked)
    {
        var notCheckedText = notChecked == 1 ? "1 check couldn't be run" : $"{notChecked} checks couldn't be run";

        if (issues > 0)
        {
            var found = $"Found {issues} thing{(issues > 1 ? "s" : "")} worth fixing above.";
            return new CardSummary(notChecked == 0 ? found : $"{found} Also, {notCheckedText}.", HasIssues: true);
        }

        return notChecked == 0
            ? new CardSummary("Everything checks out \u2014 no issues found here.", HasIssues: false)
            : new CardSummary($"Nothing wrong found, but {notCheckedText}, so this isn't a full all-clear.", HasIssues: true);
    }
}

/// <summary>What a finished checklist tells the person, and whether to show it as a warning.</summary>
public sealed record CardSummary(string Text, bool HasIssues);
