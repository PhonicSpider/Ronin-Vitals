using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// Setup records the version it installed. A copy older than that record has been swapped in some other way, and is not started.
/// Only setup writes it, so skipping updates never trips this, and installing an older version on purpose lowers it.
/// </summary>
internal static class InstalledVersion
{
    public const string FileName = "installed-version.txt";

    /// <summary>Why <paramref name="running"/> may not start, or null when it may. No record means nothing was installed by setup.</summary>
    public static string? Refusal(string? recorded, string running)
    {
        if (recorded is null) return null;
        if (!Version.TryParse(recorded.Trim(), out var installed))
            return "The record of which version was installed here is damaged, so it was not started. Run the latest setup again to put it right.";

        return Version.Parse(running) >= installed ? null
            : $"This is version {running}, but version {installed} was installed here, so it was not started. "
              + $"Run the {installed} setup to put it right. To go back to {running} on purpose, run the {running} setup.";
    }

    /// <summary>The refusal for the copy in <paramref name="root"/>.</summary>
    public static string? RefusalFor(string root, string running)
    {
        var record = Path.Combine(root, FileName);
        try
        {
            return Refusal(File.Exists(record) ? File.ReadAllText(record) : null, running);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"The record of which version was installed here couldn't be read ({exception.Message}), so it was not started.";
        }
    }
}
