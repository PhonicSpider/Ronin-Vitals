namespace RoninVitals.Services;

/// <summary>
/// Lets a check that is already running be called off. The card sets the token for the work it starts, and anything that
/// waits on an outside program (<see cref="ProcessRunner"/>) watches it, so leaving a card stops its scan instead of
/// leaving sfc or DISM running for up to twenty minutes. Fixes do not set a token, so they are never cut short.
/// </summary>
internal static class CheckCancellation
{
    private static readonly AsyncLocal<CancellationToken> Ambient = new();

    /// <summary>The token for the check running on this thread; never cancelled when no card set one.</summary>
    public static CancellationToken Current => Ambient.Value;

    /// <summary>Until disposed, work on this thread can't be called off.</summary>
    public static IDisposable Ignore()
    {
        var restore = new Restore(Ambient.Value);
        Ambient.Value = CancellationToken.None;
        return restore;
    }

    private sealed class Restore(CancellationToken token) : IDisposable
    {
        public void Dispose() => Ambient.Value = token;
    }

    public static Task<TResult> RunAsync<TResult>(Func<TResult> work, CancellationToken cancellation) =>
        Task.Run(() =>
        {
            Ambient.Value = cancellation;
            return work();
        });
}
