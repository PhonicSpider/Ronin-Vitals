namespace RoninVitals.Services;

/// <summary>Tells the published single-file app apart from a developer build run from Visual Studio or `dotnet run`.</summary>
internal static class ReleaseBuild
{
#pragma warning disable IL3000 // an empty Location is exactly how a single-file app is recognised
    public static bool IsSingleFile { get; } = string.IsNullOrEmpty(typeof(ReleaseBuild).Assembly.Location);
#pragma warning restore IL3000

    /// <summary>
    /// Only a debug build that isn't the single-file app may load an add-on that isn't signed, so the add-on can be built and tried
    /// without signing it. This is fixed when the app is compiled, so no release build ever allows it.
    /// </summary>
    public static bool AllowsUnsignedAddOns { get; } =
#if DEBUG
        !IsSingleFile;
#else
        false;
#endif
}
