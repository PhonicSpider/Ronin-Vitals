using System.Windows;
using RoninVitals.Services;

namespace RoninVitals.Views;

/// <summary>Shows the release notes for the version that was just installed, as GitHub shows them.</summary>
public partial class WhatsNewWindow : Window
{
    private readonly string _pageUrl;

    public WhatsNewWindow(WhatsNewContent content)
    {
        InitializeComponent();
        FitToScreen();
        _pageUrl = content.PageUrl;
        HeadingText.Text = $"Ronin Vitals {content.Version.Major}.{content.Version.Minor}.{content.Version.Build}";
        MarkdownRenderer.Fill(NotesPanel, MarkdownParser.Parse(content.Notes));
    }

    /// <summary>Shrinks to the usable screen area when the design size doesn't fit, as the main window does.</summary>
    private void FitToScreen()
    {
        var usableArea = SystemParameters.WorkArea;
        var fittedWidth = WindowFit.Fit(Width, MinWidth, usableArea.Width);
        var fittedHeight = WindowFit.Fit(Height, MinHeight, usableArea.Height);
        (Width, MinWidth) = (fittedWidth.Length, fittedWidth.Minimum);
        (Height, MinHeight) = (fittedHeight.Length, fittedHeight.Minimum);
    }

    /// <summary>Puts the keyboard on the notes, so arrow keys and Page Down scroll them straight away.</summary>
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        NotesScroller.Focus();
    }

    private void OnContinue(object sender, RoutedEventArgs e) => Close();

    private void OnOpenOnGitHub(object sender, RoutedEventArgs e) => MarkdownRenderer.OpenInBrowser(_pageUrl);
}
