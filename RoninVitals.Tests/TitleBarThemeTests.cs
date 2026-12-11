using System.Windows.Media;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class TitleBarThemeTests
{
    [Fact]
    public void ToColorRef_PutsBlueInTheHighByteAndRedInTheLow() =>
        Assert.Equal(0x00332211, TitleBarTheme.ToColorRef(Color.FromRgb(0x11, 0x22, 0x33)));

    [Fact]
    public void ToColorRef_TheAppsSurfaceColorIsNearBlack() =>
        Assert.Equal(0x000E0E0E, TitleBarTheme.ToColorRef(Color.FromRgb(0x0E, 0x0E, 0x0E)));
}
