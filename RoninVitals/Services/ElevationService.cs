using System.Security.Principal;

namespace RoninVitals.Services;

/// <summary>
/// Whether the current process already holds an administrator token. The manifest requests elevation
/// at launch, so this is normally true and admin-only work runs in-process. When it is false, the work goes to the
/// elevated helper (see <c>Admin.AdminAccess</c>).
/// </summary>
public static class ElevationService
{
    public static bool IsElevated { get; } =
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
}
