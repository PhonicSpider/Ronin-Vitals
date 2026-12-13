namespace RoninVitals.Services;

/// <summary>One side of a window after it has been fitted to the screen.</summary>
public readonly record struct FittedLength(double Length, double Minimum);

/// <summary>Keeps a window's size inside the usable screen area, so a small or highly scaled display never hides its edges.</summary>
public static class WindowFit
{
    public static FittedLength Fit(double desiredLength, double minimumLength, double availableLength)
    {
        var length = Math.Min(desiredLength, availableLength);
        return new FittedLength(length, Math.Min(minimumLength, length));
    }
}
