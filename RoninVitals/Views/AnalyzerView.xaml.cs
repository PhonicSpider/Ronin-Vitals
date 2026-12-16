using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RoninVitals.Analyzer;
using RoninVitals.ViewModels;

namespace RoninVitals.Views;

public partial class AnalyzerView : UserControl
{
    private AnalyzerViewModel? _viewModel;
    private GridLength _logHeight = new(1, GridUnitType.Star);

    public AnalyzerView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs change)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.Log.Lines.CollectionChanged -= OnLogChanged;
        }

        _viewModel = change.NewValue as AnalyzerViewModel;
        if (_viewModel is null) return;

        _viewModel.PropertyChanged += OnViewModelChanged;
        _viewModel.Log.Lines.CollectionChanged += OnLogChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs change)
    {
        if (change.PropertyName == nameof(AnalyzerViewModel.IsLogHidden)) ApplyLogVisibility();
        if (change.PropertyName == nameof(AnalyzerViewModel.State)) KeepFocusOnAButtonThatStillExists();
        if (change.PropertyName == nameof(AnalyzerViewModel.ToolPanel) && _viewModel?.ToolPanel is not null) MoveFocusToToolHeading();
    }

    /// <summary>Hiding the log gives its space to the results. Showing it restores the height it had.</summary>
    private void ApplyLogVisibility()
    {
        if (_viewModel is not { } viewModel) return;

        if (viewModel.IsLogHidden)
        {
            _logHeight = LogRow.Height;
            SplitterRow.Height = new GridLength(0);
            LogRow.MinHeight = 0;
            LogRow.Height = GridLength.Auto;
        }
        else
        {
            SplitterRow.Height = new GridLength(8);
            LogRow.MinHeight = 76;
            LogRow.Height = _logHeight;
        }
    }

    /// <summary>Cancel disappears when a scan ends. If it had focus, focus goes to Scan instead of being lost.</summary>
    private void KeepFocusOnAButtonThatStillExists()
    {
        if (_viewModel is { IsScanning: false } && CancelButton.IsKeyboardFocused)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => ScanButton.Focus());
    }

    /// <summary>
    /// A tool opened and its panel is now showing, so focus moves to the panel's heading. When focus is already on the tabs, as when
    /// the arrow keys are stepping along them, it stays there so the next arrow press still works.
    /// </summary>
    private void MoveFocusToToolHeading() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (!ToolTabs.IsKeyboardFocusWithin) ToolHeading.Focus();
    });

    private void OnToolPointed(object sender, RoutedEventArgs args) => _viewModel?.HoverTool((sender as FrameworkElement)?.DataContext is AnalyzerToolItem item ? item.Tool : null);

    private void OnToolLeft(object sender, RoutedEventArgs args) => _viewModel?.HoverTool(null);

    private void OnActionPointed(object sender, RoutedEventArgs args) => _viewModel?.HoverAction((sender as FrameworkElement)?.DataContext is AnalyzerActionItem item ? item.Action : null);

    private void OnActionLeft(object sender, RoutedEventArgs args) => _viewModel?.HoverAction(null);

    /// <summary>A row picked by a tool may be off screen. Scroll to it without moving focus.</summary>
    private void OnRowSelected(object sender, RoutedEventArgs args)
    {
        if (!ReferenceEquals(sender, args.OriginalSource)) return;

        (sender as FrameworkElement)?.BringIntoView();
    }

    /// <summary>Follows the newest line, without taking focus from wherever the person is.</summary>
    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs change)
    {
        if (change.Action != NotifyCollectionChangedAction.Add || LogList.Items.Count == 0) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (LogList.Items.Count > 0) LogList.ScrollIntoView(LogList.Items[^1]);
        });
    }
}
