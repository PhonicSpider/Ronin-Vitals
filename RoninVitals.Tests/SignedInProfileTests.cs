using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Places that must follow the person at the desktop, not the administrator who approved the prompt.</summary>
public class SignedInProfileTests
{
    private static PrinterState Printer(string name, bool isDefault) => new(name, isDefault, IsOffline: false, ErrorState: 0);

    [Fact]
    public void TheBuiltInAppsAreListedForTheSignedInPerson_WhenTheyAreNotTheAccountRunningVitals()
    {
        Assert.StartsWith("Get-AppxPackage -User 'S-1-5-21-1' |", ShellAppRules.ListScript(["A"], "S-1-5-21-1"));
        Assert.StartsWith("Get-AppxPackage |", ShellAppRules.ListScript(["A"], null));
    }

    [Fact]
    public void TheDefaultPrinterIsTheSignedInPersonsOwn()
    {
        var printers = PrinterRules.WithDefault([Printer("Admin's printer", true), Printer("Their printer", false)], "Their printer,winspool,Ne00:");

        Assert.Equal("Their printer", Assert.Single(printers, printer => printer.IsDefault).Name);
    }

    [Fact]
    public void TheirDefaultNotBeingListed_MeansNoDefault_NotTheAdministrators() =>
        Assert.DoesNotContain(PrinterRules.WithDefault([Printer("Admin's printer", true)], null), printer => printer.IsDefault);
}
