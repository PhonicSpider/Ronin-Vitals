using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// Holds a file open so nothing can write to, rename or delete it while it is checked and then used. The handle still lets the file be
/// read and run, so a program can start from it, but a file that was verified can't be swapped before it is used.
/// </summary>
internal static class FileGuard
{
    /// <summary>The open handle to dispose when done, or null when the file can't be held (missing, or another program is writing to it).</summary>
    public static FileStream? TryHold(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
