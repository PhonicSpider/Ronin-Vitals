using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>A built-in Windows app package a part of the desktop depends on, with what it draws.</summary>
public sealed record ShellPackage(string PackageName, string FriendlyName, string WhatItDraws);

/// <summary>A package as Windows reports it: its health ("Ok" or a problem) and version.</summary>
public sealed record InstalledPackage(string PackageName, string Status, string Version);

/// <summary>
/// Judges whether the built-in apps that draw Settings, the Start menu and the taskbar are installed and healthy. When one is damaged or
/// removed, Settings won't open or Start stops working, and nothing in Settings can fix it. Pure, so it can be tested with sample package lists.
/// </summary>
public static class ShellAppRules
{
    private const int FirstWindowsElevenBuild = 22000;

    private static readonly ShellPackage[] WindowsTenAndElevenPackages =
    [
        new("Microsoft.Windows.ShellExperienceHost", "Shell Experience Host", "the taskbar flyouts, clock and notifications"),
        new("Microsoft.Windows.StartMenuExperienceHost", "Start Menu Experience Host", "the Start menu"),
        new("windows.immersivecontrolpanel", "Settings", "the Settings app"),
    ];

    private static readonly ShellPackage WindowsElevenPackage = new("MicrosoftWindows.Client.CBS", "Windows Client shell", "the Start menu, search and taskbar parts");

    /// <summary>The packages this version of Windows should have.</summary>
    public static IReadOnlyList<ShellPackage> ExpectedPackages(int windowsBuild) =>
        windowsBuild >= FirstWindowsElevenBuild ? [.. WindowsTenAndElevenPackages, WindowsElevenPackage] : WindowsTenAndElevenPackages;

    /// <summary>Reads one "name|status|version" line the check script prints for each package it found.</summary>
    /// <summary>
    /// Lists the named packages as "name|status|version". <paramref name="userSid"/> is the signed-in person's when they are not
    /// the account running Vitals, and null otherwise. It comes from Windows, never from input.
    /// </summary>
    public static string ListScript(IEnumerable<string> packageNames, string? userSid)
    {
        var names = string.Join(",", packageNames.Select(name => $"'{name}'"));
        var user = userSid is null ? string.Empty : $" -User '{userSid}'";
        return $"Get-AppxPackage{user} | Where-Object {{ $_.Name -in @({names}) }} | ForEach-Object {{ \"$($_.Name)|$($_.Status)|$($_.Version)\" }}";
    }

    public static InstalledPackage? ParsePackageLine(string line)
    {
        var parts = line.Split('|', StringSplitOptions.TrimEntries);
        return parts.Length >= 3 && parts[0].Length > 0 ? new InstalledPackage(parts[0], parts[1], parts[2]) : null;
    }

    public static CheckResult Judge(IReadOnlyList<ShellPackage> expected, IReadOnlyList<InstalledPackage> installed)
    {
        var missing = expected.Where(package => FindInstalled(installed, package) is null).ToList();
        var unhealthy = expected.Where(package => FindInstalled(installed, package) is { } found && !IsHealthy(found)).ToList();

        if (missing.Count > 0)
            return new CheckResult(CheckStatus.Bad,
                $"{CheckText.Examples(missing.Select(package => package.FriendlyName))} {CheckText.Plural(missing.Count, "is", "are")} missing, so {missing[0].WhatItDraws} may not work. Re-registering the built-in apps usually brings it back.");

        if (unhealthy.Count > 0)
            return new CheckResult(CheckStatus.Bad,
                $"{CheckText.Examples(unhealthy.Select(package => package.FriendlyName))} {CheckText.Plural(unhealthy.Count, "is", "are")} damaged, so {unhealthy[0].WhatItDraws} may misbehave. Re-registering the built-in apps usually fixes it.");

        return new CheckResult(CheckStatus.Pass, $"The built-in apps behind Settings, Start and the taskbar are installed and healthy ({expected.Count} checked).");
    }

    public static string Describe(IReadOnlyList<ShellPackage> expected, IReadOnlyList<InstalledPackage> installed) =>
        string.Join("; ", expected.Select(package => FindInstalled(installed, package) is { } found ? $"{package.PackageName} {found.Status} {found.Version}" : $"{package.PackageName} missing"));

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<ShellPackage> expected, IReadOnlyList<InstalledPackage> installed)
    {
        var rows = expected
            .Select(package =>
            {
                var found = FindInstalled(installed, package);
                var healthy = found is not null && IsHealthy(found);
                return new ReportRow([package.FriendlyName, package.WhatItDraws, found is null ? "Missing" : healthy ? "Healthy" : found.Status, found?.Version ?? "-"],
                    healthy ? ReportRowEmphasis.Normal : ReportRowEmphasis.Notable);
            })
            .ToList();
        return [new ReportTable("Built-in apps behind Settings, Start and the taskbar", ["App", "What it draws", "State", "Version"], rows)];
    }

    private static InstalledPackage? FindInstalled(IReadOnlyList<InstalledPackage> installed, ShellPackage package) =>
        installed.FirstOrDefault(found => found.PackageName.Equals(package.PackageName, StringComparison.OrdinalIgnoreCase));

    private static bool IsHealthy(InstalledPackage package) => package.Status.Equals("Ok", StringComparison.OrdinalIgnoreCase);
}
