using System.IO;

namespace RoninVitals.Services;

/// <summary>Where setup writes what it did, so a failed update or repair can be looked into.</summary>
internal static class UpdateLog
{
    public static string Path => PortableCopy.Place(
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RoninVitals", "update.log"),
        "update.log");
}
