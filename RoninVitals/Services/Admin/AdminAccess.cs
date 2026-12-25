using RoninVitals.Models;

namespace RoninVitals.Services.Admin;

/// <summary>How the app, when it is not itself elevated, gets an admin job done.</summary>
internal static class AdminAccess
{
    public static AdminSession Session { get; } = new(new ElevatedHelperStarter());

    /// <summary>
    /// The check's result from the helper. When there is none, <paramref name="unavailable"/> is shown with the reason in the
    /// technical detail: a declined prompt is a choice, not an error.
    /// </summary>
    public static CheckResult Check(string job, CheckResult unavailable)
    {
        var reply = Session.Run(job);
        return reply.Check ?? WithoutResult(unavailable, reply);
    }

    /// <summary>A declined prompt was a choice; anything else is a failure, so its reason is said, not only kept in the detail.</summary>
    internal static CheckResult WithoutResult(CheckResult unavailable, AdminReply reply) => reply.Error == AdminReply.Declined
        ? unavailable with { TechDetail = "The administrator prompt was declined." }
        : unavailable with { ResultText = $"{unavailable.ResultText} {reply.Error}".TrimEnd(), TechDetail = reply.Error };

    public const string DeclinedChange = "You declined the administrator prompt, so nothing was changed.";

    /// <summary>A fix run by the helper. False when it ran and didn't work; throws <see cref="FixDeclinedException"/> when it didn't run.</summary>
    public static Task<bool> FixAsync(string job, string? argument = null) => Task.Run(() =>
    {
        var reply = Session.Run(job, argument);
        if (reply.ExitCode is { } exitCode) return exitCode == 0;

        throw new FixDeclinedException(reply.Error == AdminReply.Declined ? DeclinedChange : $"Nothing was changed: {reply.Error}");
    });
}
