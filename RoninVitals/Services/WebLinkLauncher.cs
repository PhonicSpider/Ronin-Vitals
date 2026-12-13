using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// Opens a web page through Explorer, so the browser starts as the signed-in person and not as the administrator Vitals runs as.
/// Only https addresses are opened, and the caller decides which hosts are allowed.
/// </summary>
public static class WebLinkLauncher
{
    public static bool Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps) return false;

        try
        {
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer, address.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            Trace.TraceWarning($"Couldn't open a web page: {exception.Message}");
            return false;
        }
    }
}
