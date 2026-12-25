using System.IO;
using RoninVitals.Services.Admin;
using Xunit;

namespace RoninVitals.Tests;

public class HelperFolderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("helper-folder-tests").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void AFolderWithoutPlantedLibrariesIsAccepted()
    {
        File.WriteAllText(Path.Combine(_folder, "RoninVitals.dll"), "");
        Assert.Null(ElevatedHelperStarter.PlantedLibrary(_folder));
    }

    [Theory]
    [InlineData("bcrypt.dll")]
    [InlineData("UCRTBASE.DLL")]
    [InlineData("version.dll")]
    public void ALibraryThatWindowsSuppliesBesideTheHelperIsNamed(string name)
    {
        File.WriteAllText(Path.Combine(_folder, name), "");
        Assert.Equal(name, ElevatedHelperStarter.PlantedLibrary(_folder), ignoreCase: true);
    }
}
