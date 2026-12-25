using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RoninVitals.Services;

/// <summary>
/// The app's own pages (reports and help) in the Edge WebView2 control. A page is served from memory under a made-up address,
/// so nothing is written to disk, and the browser is locked down: no scripts, no menus, no downloads, no new windows, and no
/// way to leave the page. Each page's own content policy also forbids loading anything from outside it.
/// </summary>
internal static class LockedBrowser
{
    public const string Address = "https://ronin-vitals-report.invalid/report.html";
    private const string BlankPage = "about:blank";

    private static readonly string UserDataFolder = PortableCopy.Place(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ronin Vitals", "WebView2"), "WebView2");

    /// <summary>
    /// Readies the control. <paramref name="page"/> is asked for the HTML each time the address is loaded.
    /// False when WebView2 can't be used on this PC.
    /// </summary>
    public static async Task<bool> TryStartAsync(WebView2 control, SolidColorBrush? background, Func<string> page)
    {
        try
        {
            if (background is not null)
                control.DefaultBackgroundColor = System.Drawing.Color.FromArgb(background.Color.A, background.Color.R, background.Color.G, background.Color.B);

            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: UserDataFolder);
            await control.EnsureCoreWebView2Async(environment);
            LockDown(control.CoreWebView2);
            ServeFromMemory(control.CoreWebView2, environment, page);
            return true;
        }
        catch (Exception exception) when (exception is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or ArgumentException or IOException)
        {
            return false;
        }
    }

    private static void LockDown(CoreWebView2 browser)
    {
        var settings = browser.Settings;
        settings.IsScriptEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false; // keeps Ctrl+S and Ctrl+P from saving or printing around the app's buttons
        settings.IsStatusBarEnabled = false;
        settings.IsWebMessageEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;

        browser.NavigationStarting += (_, args) =>
        {
            if (args.Uri != Address && args.Uri != BlankPage) args.Cancel = true;
        };
        browser.NewWindowRequested += (_, args) => args.Handled = true;
        browser.DownloadStarting += (_, args) => args.Cancel = true;
    }

    private static void ServeFromMemory(CoreWebView2 browser, CoreWebView2Environment environment, Func<string> page)
    {
        browser.AddWebResourceRequestedFilter(Address, CoreWebView2WebResourceContext.All);
        browser.WebResourceRequested += (_, args) =>
        {
            if (args.Request.Uri != Address) return;
            args.Response = environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(page())), 200, "OK", "Content-Type: text/html; charset=utf-8");
        };
    }
}
