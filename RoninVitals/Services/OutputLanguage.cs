using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Windows' own command-line tools print in the display language, and Vitals reads their English wording. On a PC set to
/// another language a check that depends on that wording would misread it and could report a false pass or a false fault,
/// so it says it was not checked instead.
/// </summary>
public static class OutputLanguage
{
    /// <summary>The result to give instead of running a check that reads English tool output, or null when this PC is set to English.</summary>
    public static CheckResult? NotReadableHere(string techCommand) => NotReadableIn(CultureInfo.CurrentUICulture, techCommand);

    internal static CheckResult? NotReadableIn(CultureInfo displayLanguage, string techCommand) =>
        displayLanguage.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? null
            : new CheckResult(
                CheckStatus.NotChecked,
                $"This check reads Windows' own tool output, which Vitals can only read in English. This PC is set to {displayLanguage.EnglishName}, so it wasn't run.",
                techCommand,
                $"Display language: {displayLanguage.Name}.");
}
