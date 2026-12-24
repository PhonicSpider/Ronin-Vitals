using RoninVitals.Models;

namespace RoninVitals.Services;

// Some networks drop ping on purpose, so silence only counts as "down" when a real connection fails too.
public static class ReachabilityRules
{
    public static CheckResult JudgeInternet(long? pingMilliseconds, bool connectWorked)
    {
        if (pingMilliseconds is not null) return new CheckResult(CheckStatus.Pass, "The remote server is responding.");

        return connectWorked
            ? new CheckResult(CheckStatus.Pass, "The internet is reachable. This network doesn't answer ping, which is normal on some networks.")
            : new CheckResult(CheckStatus.Bad, "Couldn't reach the internet - the connection may be down.");
    }

    public static CheckResult JudgeRouter(long? pingMilliseconds, bool internetWorks)
    {
        if (pingMilliseconds is not null) return new CheckResult(CheckStatus.Pass, "Your router is reachable.");

        return internetWorks
            ? new CheckResult(CheckStatus.Pass, "Your router doesn't answer ping, but traffic is getting through it to the internet.")
            : new CheckResult(CheckStatus.Bad, "Your router isn't responding.");
    }

    public static CheckResult JudgePacketLoss(int sent, int received, bool connectWorked)
    {
        var lost = sent - received;
        if (lost == 0) return new CheckResult(CheckStatus.Pass, "No packet loss detected on your connection.");

        if (received == 0 && connectWorked)
            return new CheckResult(CheckStatus.NotChecked, "The connection works, but this network doesn't answer ping, so packet loss couldn't be measured.");

        return lost * 4 <= sent
            ? new CheckResult(CheckStatus.Warn, $"Lost {lost} of {sent} test packets - some instability detected.")
            : new CheckResult(CheckStatus.Bad, $"Lost {lost} of {sent} test packets - your connection is dropping frequently.");
    }
}
