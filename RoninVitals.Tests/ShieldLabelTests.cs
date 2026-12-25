using System.Windows;
using RoninVitals.Views;
using Xunit;

namespace RoninVitals.Tests;

public class ShieldLabelTests
{
    [Fact]
    public void AShieldWithNoWordsTakesNoRoomOnceTheShieldIsGone() => UiThread.Run(() =>
    {
        var label = new ShieldLabel { Text = string.Empty };
        label.Children[0].Visibility = Visibility.Collapsed;

        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Assert.Equal(0, label.DesiredSize.Height);
    });
}
