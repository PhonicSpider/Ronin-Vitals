using System.Security.AccessControl;
using System.Security.Principal;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>The updater runs as administrator, so only administrators may put files where it runs from.</summary>
public class UpdaterFolderTests
{
    [Fact]
    public void OnlyAdministratorsAndWindowsMayWriteThere_AndNothingIsInherited()
    {
        var security = FinishMachine.AdministratorsOnlyMayWrite();
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();

        Assert.True(security.AreAccessRulesProtected);
        var writers = rules.Where(rule => (rule.FileSystemRights & (FileSystemRights.WriteData | FileSystemRights.Delete)) != 0)
            .Select(rule => (SecurityIdentifier)rule.IdentityReference).ToList();
        Assert.All(writers, sid => Assert.True(sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid)));
        Assert.Equal(2, writers.Count);
    }
}
