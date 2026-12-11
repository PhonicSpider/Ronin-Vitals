using System.Windows;
using System.Windows.Input;
using RoninVitals.ViewModels;

namespace RoninVitals.Views;

/// <summary>The loading screen shown while Ronin Vitals checks for, downloads and installs an update.</summary>
public partial class StartupWindow : Window, IStartupScreen
{
    private readonly StartupViewModel _viewModel;
    private bool _closedByFlow;

    public StartupWindow(StartupViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    /// <summary>Closing the window by hand (Alt+F4) counts as Not now, so the app still starts.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_closedByFlow) _viewModel.DeclineCommand.Execute(null);
        base.OnClosing(e);
    }

    void IStartupScreen.Close()
    {
        _closedByFlow = true;
        Close();
    }

    private void OnDragWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase) DragMove();
    }
}
