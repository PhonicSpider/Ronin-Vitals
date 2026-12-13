using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class SignedInUserTests
{
    [Fact]
    public void TheSameAccountIsNotADifferentOne() =>
        Assert.Null(SignedInUser.DifferentAccount("sam", "ACME", "SAM", "acme"));

    [Fact]
    public void ADifferentNameIsReported() =>
        Assert.Equal("sam", SignedInUser.DifferentAccount("sam", "ACME", "techadmin", "ACME"));

    [Fact]
    public void TheSameNameInAnotherDomainIsADifferentAccount() =>
        Assert.Equal("sam", SignedInUser.DifferentAccount("sam", "ACME", "sam", "LAPTOP-01"));

    [Fact]
    public void WhenWindowsWontSayWhoIsSignedInItIsTreatedAsAnotherAccount() =>
        Assert.Equal(SignedInUser.UnknownUser, SignedInUser.DifferentAccount(string.Empty, string.Empty, "techadmin", "ACME"));

    [Fact]
    public void ADomainWindowsDidNotReportDoesNotMakeTheSameNameDifferent() =>
        Assert.Null(SignedInUser.DifferentAccount("sam", string.Empty, "sam", "ACME"));
}
