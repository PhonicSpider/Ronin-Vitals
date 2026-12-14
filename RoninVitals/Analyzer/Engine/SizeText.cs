namespace RoninVitals.Analyzer;

/// <summary>Sizes written the way Explorer shows them, counting in 1024s.</summary>
public static class SizeText
{
    private const double Kilobyte = 1024;
    private const double Megabyte = Kilobyte * 1024;
    private const double Gigabyte = Megabyte * 1024;
    private const double Terabyte = Gigabyte * 1024;

    public static string Describe(long bytes) => bytes switch
    {
        _ when bytes >= Terabyte => $"{bytes / Terabyte:F1} TB",
        _ when bytes >= Gigabyte => $"{bytes / Gigabyte:F1} GB",
        _ when bytes >= Megabyte => $"{bytes / Megabyte:F0} MB",
        _ => $"{bytes / Kilobyte:F0} KB",
    };
}
