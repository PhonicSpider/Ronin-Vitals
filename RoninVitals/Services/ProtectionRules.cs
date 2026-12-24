using RoninVitals.Models;

namespace RoninVitals.Services;

public static class ProtectionRules
{
    public static CheckResult JudgeFirewall(IReadOnlyList<string> profilesOff, IReadOnlyList<string> otherFirewalls)
    {
        if (profilesOff.Count == 0) return new CheckResult(CheckStatus.Pass, "Windows Firewall is on for every kind of network.");

        var off = $"Windows Firewall is off for these networks: {string.Join(", ", profilesOff)}.";
        return otherFirewalls.Count > 0
            ? new CheckResult(CheckStatus.Warn, $"{off} Another firewall is registered ({string.Join(" and ", otherFirewalls)}); check that it is switched on.")
            : new CheckResult(CheckStatus.Bad, $"{off} Turn it on in Windows Security, under Firewall & network protection.");
    }

    // behaviour is ConsentPromptBehaviorAdmin; 0 means administrators are never asked.
    public static CheckResult JudgeAdminPrompts(bool enabled, int behaviour)
    {
        if (!enabled)
            return new CheckResult(CheckStatus.Bad, "User Account Control is switched off, so any program can change Windows without asking you.");

        return behaviour == 0
            ? new CheckResult(CheckStatus.Warn, "User Account Control is set to never notify, so programs gain administrator rights without asking.")
            : new CheckResult(CheckStatus.Pass, "Windows asks before a program makes administrator changes.");
    }

    public static CheckResult JudgeRemoteDesktop(bool enabled, bool requiresSignInFirst)
    {
        if (!enabled) return new CheckResult(CheckStatus.Pass, "Remote Desktop is off, so nobody can sign in to this PC over the network that way.");

        return requiresSignInFirst
            ? new CheckResult(CheckStatus.Warn, "Remote Desktop is on. If you didn't turn it on, turn it off in Settings, System, Remote Desktop.")
            : new CheckResult(CheckStatus.Bad, "Remote Desktop is on and lets people reach the sign-in screen without proving who they are first. Turn it off, or require Network Level Authentication.");
    }
}
