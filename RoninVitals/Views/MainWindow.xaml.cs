using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using RoninVitals.Modules;
using RoninVitals.Services;
using RoninVitals.ViewModels;

namespace RoninVitals.Views;

public partial class MainWindow : Window
{
    private IInputElement? _lastFocusInScreen;

    public MainWindow()
    {
        InitializeComponent();
        FitToScreen();
        SourceInitialized += (_, _) => TitleBarTheme.Apply(this, (Color)FindResource("Vitals.Surface.Color"), (Color)FindResource("Vitals.Text.Color"));
        DataContext = new ShellViewModel();
        _ = new CloseGuard(this, () => DataContext is ShellViewModel shell ? shell.CanCloseAsync() : Task.FromResult(true));

        var descriptor = DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl));
        descriptor.AddValueChanged(ScreenHost, (_, _) =>
        {
            AnimateScreenTransition();
            FocusScreen();
        });
        Loaded += (_, _) => FocusScreen();

        // The screen is switched off while a report is open; hand focus back to where it was when the report closes.
        ScreenHost.GotKeyboardFocus += (_, args) =>
        {
            if (ScreenHost.IsEnabled) _lastFocusInScreen = args.NewFocus;
        };
        ScreenHost.IsEnabledChanged += (_, args) =>
        {
            if (args.NewValue is true) MoveFocus(() => _lastFocusInScreen?.Focus());
        };
    }

    /// <summary>Focus goes to the screen's headline, so a screen reader announces where the user is, and Tab then reaches the first control.</summary>
    private void FocusScreen() => MoveFocus(() =>
    {
        if (FindHeadline(ScreenHost) is { } headline) headline.Focus();
        else ScreenHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    });

    private static TextBlock? FindHeadline(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is TextBlock headline && AutomationProperties.GetHeadingLevel(headline) == AutomationHeadingLevel.Level1) return headline;
            if (FindHeadline(child) is { } nested) return nested;
        }
        return null;
    }

    /// <summary>The control that had focus is gone after the screen changes, which would send keyboard and screen reader users back to the top of the window.</summary>
    private void MoveFocus(Action moveFocus) => Dispatcher.BeginInvoke(DispatcherPriority.Input, moveFocus);

    /// <summary>The design size is 1040 by 760, which does not fit a 1366 by 768 laptop at 125% scaling; shrink to the usable area when needed.</summary>
    private void FitToScreen()
    {
        var usableArea = SystemParameters.WorkArea;
        var fittedWidth = WindowFit.Fit(Width, MinWidth, usableArea.Width);
        var fittedHeight = WindowFit.Fit(Height, MinHeight, usableArea.Height);
        (Width, MinWidth) = (fittedWidth.Length, fittedWidth.Minimum);
        (Height, MinHeight) = (fittedHeight.Length, fittedHeight.Minimum);
    }

    private void AnimateScreenTransition()
    {
        ScreenHost.Opacity = 0;
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(500))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ScreenHost.BeginAnimation(UIElement.OpacityProperty, fadeIn);
    }
}
