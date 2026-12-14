namespace RoninVitals.Analyzer;

/// <summary>What the scan is running on: the bitness of the app and of Windows.</summary>
public sealed record ScanEnvironment(bool Is64BitProcess, bool Is64BitOperatingSystem)
{
    public static ScanEnvironment Current => new(Environment.Is64BitProcess, Environment.Is64BitOperatingSystem);
}

/// <summary>Which engine to use, and anything the person should be told about why.</summary>
public sealed record ScanAdvice(bool UseFastScan, IReadOnlyList<string> Notes);

/// <summary>
/// Rules for choosing the engine that depend on the machine, not the drive's format. The fast scan holds the drive's whole file
/// table in memory. Measured on a real 2.3 million item drive, a 32-bit process peaked at 1.4 GB with the fast scan and 1.0 GB
/// with the directory walk, against a 2 GB limit, so large drives go to the walk on the 32-bit build.
/// </summary>
public static class ScanPolicy
{
    /// <summary>On the 32-bit build, an NTFS drive with more than this in use is scanned by the directory walk.</summary>
    public const long FastScanLimitFor32BitBytes = 500L * 1024 * 1024 * 1024;

    public static ScanAdvice Advise(ScanEnvironment environment, bool isNtfs, long usedBytes, string driveRoot)
    {
        var notes = new List<string>();
        var useFastScan = isNtfs;

        if (isNtfs && !environment.Is64BitProcess && usedBytes > FastScanLimitFor32BitBytes)
        {
            useFastScan = false;
            notes.Add($"[Engine] This is the 32-bit build, and {driveRoot} has {SizeText.Describe(usedBytes)} in use. The fast scan keeps the whole file table in memory and could run out of it, so the directory walk is used instead. It is slower. The 64-bit build has no such limit.");
        }

        if (!environment.Is64BitProcess && environment.Is64BitOperatingSystem)
        {
            notes.Add("[Engine] This is the 32-bit build on 64-bit Windows, so Windows shows it a redirected copy of the System32 folder and sizes inside C:\\Windows\\System32 can be wrong. The 64-bit build reads it correctly.");
        }

        return new ScanAdvice(useFastScan, notes);
    }
}
