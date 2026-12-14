using System.Diagnostics;
using System.IO;

namespace RoninVitals.Tests;

/// <summary>Makes a real directory junction for a test. Needs no special rights.</summary>
internal static class TestJunction
{
    public static void Create(string linkPath, string targetPath)
    {
        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0 || !Directory.Exists(linkPath)) throw new InvalidOperationException("The test junction could not be made.");
    }

    /// <summary>Removes the junction itself, never what it points to.</summary>
    public static void Remove(string linkPath)
    {
        if (Directory.Exists(linkPath)) Directory.Delete(linkPath, recursive: false);
    }
}
