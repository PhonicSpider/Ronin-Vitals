using System.Windows;
using System.Windows.Controls;
using RoninVitals.Services;
using RoninVitals.Services.Admin;

namespace RoninVitals.Views;

/// <summary>
/// A button's words, with the Windows shield in front when pressing it will bring up the administrator prompt. No shield when
/// the app already has the rights, either itself or through a running helper.
/// </summary>
public sealed class ShieldLabel : StackPanel
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(ShieldLabel), new PropertyMetadata(string.Empty, (label, change) => ((ShieldLabel)label)._words.Text = (string)change.NewValue));

    private readonly TextBlock _shield = new() { Text = "\uEA18", FontFamily = new("Segoe MDL2 Assets"), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _words = new() { VerticalAlignment = VerticalAlignment.Center };

    public ShieldLabel()
    {
        Orientation = Orientation.Horizontal;
        Children.Add(_shield);
        Children.Add(_words);
        Loaded += (_, _) =>
        {
            AdminAccess.Session.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => AdminAccess.Session.Changed -= Refresh;
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private void Refresh() => Dispatcher.BeginInvoke(() =>
        _shield.Visibility = ElevationService.IsElevated || AdminAccess.Session.IsOn ? Visibility.Collapsed : Visibility.Visible);
}
