using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RoninVitals.ViewModels;

namespace RoninVitals.Views;

public partial class DebloatView : UserControl
{
    public DebloatView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs change)
    {
        if (change.OldValue is DebloatViewModel previous) previous.PropertyChanged -= ScrollToTopOnNewStep;
        if (change.NewValue is DebloatViewModel viewModel) viewModel.PropertyChanged += ScrollToTopOnNewStep;
    }

    /// <summary>The review and the result sit at the top, which may be scrolled out of sight when they appear.</summary>
    private void ScrollToTopOnNewStep(object? sender, PropertyChangedEventArgs change)
    {
        var hasNewResult = change.PropertyName == nameof(DebloatViewModel.ResultMessage)
            && sender is DebloatViewModel { ResultMessage: not null };
        if (hasNewResult || change.PropertyName == nameof(DebloatViewModel.IsReviewing))
            Scroller.ScrollToTop();

        if (change.PropertyName == nameof(DebloatViewModel.IsReviewing) && sender is DebloatViewModel viewModel)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (viewModel.IsReviewing ? MakeChangesButton : ReviewButton).Focus());
    }
}
