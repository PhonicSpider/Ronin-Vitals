using System.IO;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>A file that was checked must not be swappable until it has been used.</summary>
public sealed class FileGuardTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "vitals-guard-" + Guid.NewGuid().ToString("N")[..8] + ".bin");

    public FileGuardTests() => File.WriteAllBytes(_path, [1, 2, 3]);

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void AHeldFileCannotBeOverwrittenRenamedOrDeleted()
    {
        using var held = FileGuard.TryHold(_path);

        Assert.NotNull(held);
        Assert.ThrowsAny<IOException>(() => File.WriteAllBytes(_path, [9]));
        Assert.ThrowsAny<IOException>(() => File.Move(_path, _path + ".moved"));
        Assert.ThrowsAny<IOException>(() => File.Delete(_path));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(_path)); // still readable
    }

    [Fact]
    public void AFileIsFreeAgainOnceTheHoldIsReleased()
    {
        FileGuard.TryHold(_path)!.Dispose();

        File.WriteAllBytes(_path, [9]);

        Assert.Equal(new byte[] { 9 }, File.ReadAllBytes(_path));
    }

    [Fact]
    public void AMissingFileCannotBeHeld() =>
        Assert.Null(FileGuard.TryHold(_path + ".missing"));

    [Fact]
    public void AFileAnotherProgramIsWritingToCannotBeHeld()
    {
        using var writer = new FileStream(_path, FileMode.Open, FileAccess.Write, FileShare.Read);

        Assert.Null(FileGuard.TryHold(_path));
    }
}
