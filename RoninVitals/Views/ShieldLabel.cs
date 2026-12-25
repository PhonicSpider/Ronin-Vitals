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
        nameof(Text), typeof(string), typeof(ShieldLabel), new PropertyMetadata(string.Empty, (label, change) => ((ShieldLabel)label).ShowWords((string)change.NewValue)));

    public static readonly DependencyProperty NeededProperty = DependencyProperty.Register(
        nameof(Needed), typeof(bool), typeof(ShieldLabel), new PropertyMetadata(true, (label, _) => ((ShieldLabel)label).Refresh()));

    private readonly TextBlock _shield = new() { Text = "\uEA18", FontFamily = new("Segoe MDL2 Assets"), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    // Hidden until given words: an empty line would still take height on a label that is only a shield.
    private readonly TextBlock _words = new() { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };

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

    /// <summary>False for a button whose action needs no rights.</summary>
    public bool Needed
    {
        get => (bool)GetValue(NeededProperty);
        set => SetValue(NeededProperty, value);
    }

    private void ShowWords(string words)
    {
        _words.Text = words;
        _words.Visibility = words.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Refresh() => Dispatcher.BeginInvoke(() =>
        _shield.Visibility = !Needed || ElevationService.IsElevated || AdminAccess.Session.IsOn ? Visibility.Collapsed : Visibility.Visible);
}
