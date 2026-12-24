using System.IO;
using Microsoft.Win32;
using RoninVitals.Models;

namespace RoninVitals.Services;

public static class ProtectionDiagnosticsService
{
    private const string SystemPolicyKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
    private const string TerminalServerKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    private const string TerminalPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";
    private const int PromptForNonWindowsPrograms = 5;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(30);

    public static CheckResult CheckFirewallOn()
    {
        const string techCommand = "Get-NetFirewallProfile -PolicyStore ActiveStore | Select Name,Enabled";
        var run = PowerShellRunner.Run("Get-NetFirewallProfile -PolicyStore ActiveStore | ForEach-Object { \"$($_.Name)=$($_.Enabled)\" }", QueryTimeout);
        var profiles = run.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (!run.Succeeded || profiles.Length == 0)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read whether Windows Firewall is on.", techCommand, run.TimedOut ? "Timed out." : run.Error);

        var off = profiles.Where(line => line.EndsWith("=False", StringComparison.OrdinalIgnoreCase)).Select(line => line.Split('=')[0]).ToList();
        var others = off.Count > 0 ? WebAccessDiagnosticsService.FindOtherFirewalls() : [];
        return ProtectionRules.JudgeFirewall(off, others) with { TechCommand = techCommand, TechDetail = string.Join("; ", profiles) };
    }

    public static CheckResult CheckAdminPrompts()
    {
        const string techCommand = $@"Get-ItemProperty 'HKLM:\{SystemPolicyKey}' | Select EnableLUA,ConsentPromptBehaviorAdmin";
        return Read(techCommand, "Couldn't read your User Account Control setting.", () =>
        {
            var enabled = ReadNumber(SystemPolicyKey, "EnableLUA") != 0;
            var behaviour = ReadNumber(SystemPolicyKey, "ConsentPromptBehaviorAdmin") ?? PromptForNonWindowsPrograms;
            return ProtectionRules.JudgeAdminPrompts(enabled, behaviour) with { TechDetail = $"EnableLUA = {enabled}, ConsentPromptBehaviorAdmin = {behaviour}." };
        });
    }

    public static CheckResult CheckRemoteDesktop()
    {
        const string techCommand = $@"Get-ItemProperty 'HKLM:\{TerminalServerKey}' | Select fDenyTSConnections";
        return Read(techCommand, "Couldn't read whether Remote Desktop is on.", () =>
        {
            // A policy value, where set, wins over the ordinary setting. Windows' default is "denied".
            var denied = ReadNumber(TerminalPolicyKey, "fDenyTSConnections") ?? ReadNumber(TerminalServerKey, "fDenyTSConnections") ?? 1;
            var signInFirst = (ReadNumber(TerminalPolicyKey, "UserAuthentication") ?? ReadNumber(TerminalServerKey + @"\WinStations\RDP-Tcp", "UserAuthentication") ?? 1) == 1;
            return ProtectionRules.JudgeRemoteDesktop(denied == 0, signInFirst) with { TechDetail = $"fDenyTSConnections = {denied}, sign-in required first = {signInFirst}." };
        });
    }

    private static CheckResult Read(string techCommand, string failureText, Func<CheckResult> judge)
    {
        try
        {
            return judge() with { TechCommand = techCommand };
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return new CheckResult(CheckStatus.NotChecked, failureText, techCommand, CheckText.DescribeException(exception));
        }
    }

    private static int? ReadNumber(string keyPath, string valueName)
    {
        using RegistryKey? key = NativeRegistry.LocalMachine.OpenSubKey(keyPath);
        return key?.GetValue(valueName) is int number ? number : null;
    }
}
