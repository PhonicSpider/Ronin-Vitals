using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RoninVitals.Modules;
using RoninVitals.Services;
using RoninVitals.ViewModels;

namespace RoninVitals.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        FitToScreen();
        SourceInitialized += (_, _) => TitleBarTheme.Apply(this, (Color)FindResource("Vitals.Surface.Color"), (Color)FindResource("Vitals.Text.Color"));
        DataContext = new ShellViewModel();
        _ = new CloseGuard(this, () => DataContext is ShellViewModel shell ? shell.CanCloseAsync() : Task.FromResult(true));

        var descriptor = DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl));
        descriptor.AddValueChanged(ScreenHost, (_, _) => AnimateScreenTransition());
    }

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
