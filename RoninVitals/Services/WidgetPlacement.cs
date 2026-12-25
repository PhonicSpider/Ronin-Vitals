using System.IO;
using System.Text.Json;
using System.Windows;

namespace RoninVitals.Services;

public enum WidgetCorner { None, TopRight, TopLeft, BottomLeft, BottomRight }

/// <summary>Where the widget was left: pinned to a corner, or wherever it was dragged.</summary>
public sealed record WidgetPosition(double Left, double Top, WidgetCorner Corner);

/// <summary>Where the widget goes on the screen.</summary>
public static class WidgetPlacement
{
    private const double Gap = 12;

    public static WidgetCorner NextCorner(WidgetCorner corner) => corner == WidgetCorner.BottomRight ? WidgetCorner.TopRight : corner + 1;

    public static Point CornerPoint(WidgetCorner corner, Rect area, Size size) => new(
        corner is WidgetCorner.TopLeft or WidgetCorner.BottomLeft ? area.Left + Gap : area.Right - size.Width - Gap,
        corner is WidgetCorner.TopLeft or WidgetCorner.TopRight ? area.Top + Gap : area.Bottom - size.Height - Gap);

    /// <summary>The saved place, or the top right corner when there is none or it is no longer on any screen.</summary>
    public static Point Place(WidgetPosition? saved, Rect workArea, Rect allScreens, Size size)
    {
        if (saved is { Corner: not WidgetCorner.None }) return CornerPoint(saved.Corner, workArea, size);
        if (saved is not null && allScreens.Contains(new Point(saved.Left + size.Width / 2, saved.Top + Gap))) return new(saved.Left, saved.Top);

        return CornerPoint(WidgetCorner.TopRight, workArea, size);
    }
}

/// <summary>Remembers the widget's place. A failure is returned in words and never stops the widget.</summary>
public sealed class WidgetPositionStore(string path)
{
    public static WidgetPositionStore ForThisPc() => new(PortableCopy.Place(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ronin Vitals", "widget.json"), "widget.json"));

    public (WidgetPosition? Position, string? Problem) Load()
    {
        try
        {
            if (!File.Exists(path)) return (null, null);
            var saved = JsonSerializer.Deserialize<WidgetPosition>(File.ReadAllText(path));
            return saved is not null && Enum.IsDefined(saved.Corner) ? (saved, null) : (null, Damaged);
        }
        catch (JsonException)
        {
            return (null, Damaged);
        }
        catch (UnauthorizedAccessException)
        {
            return (null, "Windows refused access to the widget's saved place, so it starts in the corner.");
        }
        catch (IOException exception)
        {
            return (null, $"The widget's saved place couldn't be read: {exception.Message}");
        }
    }

    public string? Save(WidgetPosition position)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(position));
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return "The widget's place can't be remembered: Windows refused to write it.";
        }
        catch (IOException exception)
        {
            return $"The widget's place can't be remembered: {exception.Message}";
        }
    }

    private const string Damaged = "The widget's saved place was damaged, so it starts in the corner.";
}
