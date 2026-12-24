namespace RoninVitals.Services.Admin;

/// <summary>
/// The switch for running the app as a normal user with a separate admin helper. Off until that work is finished: the app runs
/// as administrator, and nothing offers or starts the helper.
/// </summary>
internal static class AdminSplit
{
    public static bool IsOn => false;
}
