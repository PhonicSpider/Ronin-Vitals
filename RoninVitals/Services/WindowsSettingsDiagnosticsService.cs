using System.Management;
using Microsoft.Win32;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>Read-only checks of the things that can stop a Windows setting from changing: activation, management, tweak tools and the built-in shell apps.</summary>
public static class WindowsSettingsDiagnosticsService
{
    /// <summary>The licensing id Windows itself is listed under, whatever the edition.</summary>
    private const string WindowsApplicationId = "55c92734-d682-4d71-983e-d6ec3f16059f";
    private const string EnrollmentsKey = @"SOFTWARE\Microsoft\Enrollments";

    /// <summary>Work or school accounts signed in to this user, such as through Office or Teams, without the PC being managed.</summary>
    private const string RegisteredWorkAccountsKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\WorkplaceJoin\JoinInfo";
    private const string CloudDomainJoinKey = @"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo";
    private const int EnrolledState = 1;
    private static readonly TimeSpan PackageListTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Whether Windows is activated. An unactivated Windows locks personalisation and eventually limits features.</summary>
    public static CheckResult CheckActivation()
    {
        const string techCommand = "Get-CimInstance SoftwareLicensingProduct -Filter \"ApplicationId='55c92734-d682-4d71-983e-d6ec3f16059f' AND PartialProductKey IS NOT NULL\" | Select Name,LicenseStatus,GracePeriodRemaining,ProductKeyChannel";
        try
        {
            var state = ReadActivation();
            return ActivationRules.Judge(state) with { TechCommand = techCommand, TechDetail = ActivationRules.Describe(state), Tables = ActivationRules.BuildTables(state) };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read Windows' activation status.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static ActivationState? ReadActivation()
    {
        using var searcher = new ManagementObjectSearcher(
            $"SELECT Name, LicenseStatus, GracePeriodRemaining, ProductKeyChannel FROM SoftwareLicensingProduct WHERE ApplicationId='{WindowsApplicationId}' AND PartialProductKey IS NOT NULL");
        foreach (ManagementBaseObject product in searcher.Get())
        {
            using (product)
            {
                return new ActivationState(
                    LicenseStatus: Convert.ToInt32(product["LicenseStatus"]),
                    ProductName: product["Name"] as string ?? string.Empty,
                    KeyChannel: product["ProductKeyChannel"] as string ?? string.Empty,
                    GraceMinutes: Convert.ToInt64(product["GracePeriodRemaining"] ?? 0));
            }
        }

        return null;
    }

    /// <summary>Whether a company or school manages this PC through a domain, a work account or device management.</summary>
    public static CheckResult CheckManagedByOrganization()
    {
        const string techCommand = "(Get-CimInstance Win32_ComputerSystem).PartOfDomain; dsregcmd /status | Select-String 'AzureAdJoined|WorkplaceJoined|DomainJoined'; Get-ChildItem 'HKLM:\\SOFTWARE\\Microsoft\\Enrollments'";
        try
        {
            using var user = UserLocations.Resolve();
            if (user is null) return UserLocations.Unavailable(techCommand);

            var state = ReadManagement(user);
            return ManagementRules.Judge(state) with { TechCommand = techCommand, TechDetail = ManagementRules.Describe(state), Tables = ManagementRules.BuildTables(state) };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't tell whether a company or school manages this PC.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static ManagementState ReadManagement(UserLocations user)
    {
        var domainName = string.Empty;
        var domainJoined = false;
        using (var searcher = new ManagementObjectSearcher("SELECT PartOfDomain, Domain FROM Win32_ComputerSystem"))
        {
            foreach (ManagementBaseObject system in searcher.Get())
            {
                using (system)
                {
                    domainJoined = system["PartOfDomain"] is true;
                    domainName = domainJoined ? system["Domain"] as string ?? string.Empty : string.Empty;
                }
            }
        }

        using var cloudJoin = NativeRegistry.LocalMachine.OpenSubKey(CloudDomainJoinKey);
        using var registeredAccounts = user.Hive.OpenSubKey(RegisteredWorkAccountsKey);
        return new ManagementState(domainJoined, domainName, cloudJoin?.GetSubKeyNames().Length > 0, HasDeviceManagementEnrolment(), registeredAccounts?.GetSubKeyNames().Length ?? 0);
    }

    /// <summary>Windows keeps three built-in entries on every PC; only another provider, with an enrolled state, is a real management server.</summary>
    private static bool HasDeviceManagementEnrolment()
    {
        using var enrollments = NativeRegistry.LocalMachine.OpenSubKey(EnrollmentsKey);
        if (enrollments is null) return false;

        foreach (var name in enrollments.GetSubKeyNames())
        {
            using var enrollment = enrollments.OpenSubKey(name);
            if (enrollment is null) continue;
            if (ManagementRules.IsRealEnrolmentProvider(enrollment.GetValue("ProviderID") as string) && enrollment.GetValue("EnrollmentState") is EnrolledState)
                return true;
        }

        return false;
    }

    /// <summary>Clean-up, optimiser and privacy tools, whose changes outlast the tool.</summary>
    public static CheckResult CheckTweakTools()
    {
        const string techCommand = "Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*','HKLM:\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*' | Where-Object DisplayName -match 'CCleaner|IObit|ShutUp10|Winaero|Wise Care'";
        try
        {
            var tools = TweakToolRules.Find(InstalledPrograms.Read());
            return TweakToolRules.Judge(tools) with { TechCommand = techCommand, TechDetail = TweakToolRules.Describe(tools), Tables = TweakToolRules.BuildTables(tools) };
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't list the installed programs.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Whether the built-in apps that draw Settings, Start and the taskbar are installed and healthy.</summary>
    public static CheckResult CheckShellApps()
    {
        const string techCommand = "Get-AppxPackage Microsoft.Windows.ShellExperienceHost,Microsoft.Windows.StartMenuExperienceHost,windows.immersivecontrolpanel | Select Name,Status,Version";
        var build = Environment.OSVersion.Version.Build;
        var expected = ShellAppRules.ExpectedPackages(build);
        using var user = UserLocations.Resolve();
        if (user is null) return UserLocations.Unavailable(techCommand);
        var script = ShellAppRules.ListScript(expected.Select(package => package.PackageName), user.Sid);

        var run = PowerShellRunner.Run(script, PackageListTimeout, ScriptNeeds.WindowsPowerShellOnly);
        if (!run.Succeeded)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't list the built-in apps behind Settings and Start.", techCommand, run.Error);

        var installed = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ShellAppRules.ParsePackageLine)
            .OfType<InstalledPackage>()
            .ToList();
        return ShellAppRules.Judge(expected, installed) with { TechCommand = techCommand, TechDetail = ShellAppRules.Describe(expected, installed), Tables = ShellAppRules.BuildTables(expected, installed) };
    }
}
