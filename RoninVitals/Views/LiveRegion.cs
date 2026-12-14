using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace RoninVitals.Views;

/// <summary>
/// Makes a text block announce itself to screen readers whenever its text changes or it appears. WPF marks a text block as a
/// live region but never tells the screen reader that its text changed, so this raises that event itself.
/// </summary>
public static class LiveRegion
{
    public static readonly DependencyProperty AnnouncesProperty =
        DependencyProperty.RegisterAttached("Announces", typeof(bool), typeof(LiveRegion), new PropertyMetadata(false, OnAnnouncesChanged));

    /// <summary>Mirrors the text block's text so a change calls back here. A binding, unlike a property descriptor, keeps nothing alive after the view is gone.</summary>
    private static readonly DependencyProperty ObservedTextProperty =
        DependencyProperty.RegisterAttached("ObservedText", typeof(string), typeof(LiveRegion), new PropertyMetadata(null, (element, _) => Announce(element)));

    public static bool GetAnnounces(DependencyObject element) => (bool)element.GetValue(AnnouncesProperty);

    public static void SetAnnounces(DependencyObject element, bool value) => element.SetValue(AnnouncesProperty, value);

    private static void OnAnnouncesChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TextBlock textBlock) return;

        if (args.NewValue is true)
        {
            AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);
            BindingOperations.SetBinding(textBlock, ObservedTextProperty, new Binding(nameof(TextBlock.Text)) { Source = textBlock, Mode = BindingMode.OneWay });
            textBlock.IsVisibleChanged += AnnounceWhenShown;
        }
        else
        {
            BindingOperations.ClearBinding(textBlock, ObservedTextProperty);
            textBlock.IsVisibleChanged -= AnnounceWhenShown;
        }
    }

    private static void AnnounceWhenShown(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true) Announce((DependencyObject)sender);
    }

    /// <summary>Waits until the text block is laid out, because a hidden element is not in the tree the screen reader sees.</summary>
    private static void Announce(DependencyObject element)
    {
        if (element is not TextBlock { IsVisible: true } textBlock || string.IsNullOrWhiteSpace(textBlock.Text)) return;
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;

        textBlock.Dispatcher.BeginInvoke(DispatcherPriority.Background,
            () => UIElementAutomationPeer.CreatePeerForElement(textBlock)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }
}
