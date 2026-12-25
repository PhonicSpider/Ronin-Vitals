namespace RoninVitals.Services.Admin;

/// <summary>The app runs as the person using the PC, and a separate elevated helper does the jobs that need administrator rights.</summary>
internal static class AdminSplit
{
    public static bool IsOn => true;
}
