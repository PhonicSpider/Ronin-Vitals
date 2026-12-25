using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RoninVitals.Services;
using RoninVitals.ViewModels;

namespace RoninVitals.Views;

public partial class DocumentsWindow : Window
{
    private readonly DocumentsViewModel _documents = new();

    public DocumentsWindow()
    {
        InitializeComponent();
        DataContext = _documents;
        Loaded += OnLoaded;
        Closed += (_, _) => Browser.Dispose();
    }

    private void OnClose(object sender, ExecutedRoutedEventArgs e) => Close();

    private async void OnLoaded(object sender, RoutedEventArgs routedEventArgs)
    {
        if (!await LockedBrowser.TryStartAsync(Browser, FindResource("Vitals.Surface.Brush") as SolidColorBrush, () => _documents.SelectedDocument?.Html ?? ""))
        {
            Browser.Visibility = Visibility.Collapsed;
            ProblemText.Text = "Documents can't be shown because Microsoft Edge WebView2 isn't available on this PC. " +
                               "It may be missing, damaged or blocked. Installing \"WebView2 Runtime\" from Microsoft usually fixes it.";
            return;
        }

        _documents.PropertyChanged += OnSelectionChanged;
        Browser.CoreWebView2.Navigate(LockedBrowser.Address);
    }

    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs changed)
    {
        if (changed.PropertyName == nameof(DocumentsViewModel.SelectedDocument) && _documents.SelectedDocument is not null)
            Browser.CoreWebView2?.Navigate(LockedBrowser.Address);
    }
}
