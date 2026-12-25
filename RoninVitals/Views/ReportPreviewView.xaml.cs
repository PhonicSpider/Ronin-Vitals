using RoninVitals.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RoninVitals.ViewModels;

namespace RoninVitals.Views;

/// <summary>
/// Shows a report's HTML in the app using the Edge WebView2 control. The page is served from memory under a made-up address,
/// so nothing is written to disk, and the browser is locked down: no scripts, no menus, no downloads, no new windows, and no
/// way to leave the report. The report's own content policy also forbids loading anything from outside it.
/// </summary>
public partial class ReportPreviewView : UserControl
{
    private bool _started;

    public ReportPreviewView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += (_, _) => ReportBrowser.Dispose();
    }

    private async void OnLoaded(object sender, RoutedEventArgs routedEventArgs)
    {
        GoBackButton.Focus();
        if (_started || DataContext is not ReportPreviewViewModel preview) return;
        _started = true;
        await ShowReportAsync(preview);
    }

    private async Task ShowReportAsync(ReportPreviewViewModel preview)
    {
        if (await LockedBrowser.TryStartAsync(ReportBrowser, FindResource("Vitals.Surface.Brush") as SolidColorBrush, () => preview.Html))
        {
            ReportBrowser.CoreWebView2.Navigate(LockedBrowser.Address);
            return;
        }

        // Saving still works, so the user can open the saved file in their own browser.
        ReportBrowser.Visibility = Visibility.Collapsed;
        LoadingText.Text = "The report can't be shown here because Microsoft Edge WebView2 isn't available on this PC. " +
                           "You can still save it and open the file in your browser.";
    }
}
