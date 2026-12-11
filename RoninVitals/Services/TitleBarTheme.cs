using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace RoninVitals.Services;

/// <summary>Paints a window's title bar in the app's dark colors. Needs Windows 11 for exact colors; older builds keep their own.</summary>
internal static class TitleBarTheme
{
    private const int UseImmersiveDarkModeAttribute = 20;
    private const int CaptionColorAttribute = 35;
    private const int CaptionTextColorAttribute = 36;

    public static void Apply(Window window, Color background, Color text)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetAttribute(handle, UseImmersiveDarkModeAttribute, 1);
        SetAttribute(handle, CaptionColorAttribute, ToColorRef(background));
        SetAttribute(handle, CaptionTextColorAttribute, ToColorRef(text));
    }

    /// <summary>Windows expects colors as 0x00BBGGRR, the reverse of the usual RGB order.</summary>
    internal static int ToColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);

    // A failure only means the Windows version doesn't support the attribute, so the default title bar stays.
    private static void SetAttribute(IntPtr windowHandle, int attribute, int value) =>
        DwmSetWindowAttribute(windowHandle, attribute, ref value, sizeof(int));

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr windowHandle, int attribute, ref int value, int valueSize);
}
