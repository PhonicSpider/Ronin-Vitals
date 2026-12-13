using System.Diagnostics;
using System.IO;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public sealed class FolderCleanerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vitals-clean-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _folder;
    private readonly string _outside;

    public FolderCleanerTests()
    {
        _folder = Path.Combine(_root, "target");
        _outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(_folder);
        Directory.CreateDirectory(_outside);
    }

    public void Dispose()
    {
        // Remove any junction by itself first, so cleaning up can never reach the folder it points to.
        foreach (var link in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories).Where(IsLink).ToList())
            Directory.Delete(link, recursive: false);
        Directory.Delete(_root, recursive: true);
    }

    private static bool IsLink(string folder) => new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint);

    private string WriteFile(string folder, string relativePath, TimeSpan? age = null)
    {
        var path = Path.Combine(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[10]);
        if (age is { } fileAge) File.SetLastWriteTimeUtc(path, DateTime.UtcNow - fileAge);
        return path;
    }

    /// <summary>A junction (folder link) needs no administrator rights to create.</summary>
    private static void MakeJunction(string linkPath, string targetPath)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.WaitForExit();
        Assert.True(Directory.Exists(linkPath), "the test could not create a junction");
    }

    [Fact]
    public void ClearContents_RemovesFilesAndSubfoldersButKeepsTheFolder()
    {
        WriteFile(_folder, "a.bin");
        WriteFile(_folder, Path.Combine("nested", "deeper", "c.bin"));

        var deleted = FolderCleaner.ClearContents(_folder);

        Assert.Equal(2, deleted);
        Assert.True(Directory.Exists(_folder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    [Fact]
    public void ClearContents_LeavesALockedFileInPlaceInsteadOfFailing()
    {
        WriteFile(_folder, "free.bin");
        var lockedPath = WriteFile(_folder, "locked.bin");

        using (new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            FolderCleaner.ClearContents(_folder);
        }

        Assert.False(File.Exists(Path.Combine(_folder, "free.bin")));
        Assert.True(File.Exists(lockedPath));
    }

    [Fact]
    public void ClearContents_NeverFollowsAFolderLinkOutOfTheFolder()
    {
        var outsideFile = WriteFile(_outside, "precious.docx");
        MakeJunction(Path.Combine(_folder, "link"), _outside);
        WriteFile(_folder, "cache.bin");

        FolderCleaner.ClearContents(_folder);

        Assert.True(File.Exists(outsideFile));
        Assert.False(File.Exists(Path.Combine(_folder, "cache.bin")));
    }

    [Fact]
    public void ClearContents_DoesNothingWhenTheFolderItselfIsALink()
    {
        var outsideFile = WriteFile(_outside, "precious.docx");
        var linkedFolder = Path.Combine(_root, "linked-cache");
        MakeJunction(linkedFolder, _outside);

        var deleted = FolderCleaner.ClearContents(linkedFolder);

        Assert.Equal(0, deleted);
        Assert.True(File.Exists(outsideFile));
    }

    [Fact]
    public void ClearContents_WithAMinimumAgeKeepsRecentFilesAndDeletesOldOnes()
    {
        var recent = WriteFile(_folder, "installer-in-use.tmp", TimeSpan.FromMinutes(5));
        var old = WriteFile(_folder, "stale.tmp", TimeSpan.FromDays(3));

        var deleted = FolderCleaner.ClearContents(_folder, TimeSpan.FromHours(24));

        Assert.Equal(1, deleted);
        Assert.True(File.Exists(recent));
        Assert.False(File.Exists(old));
    }

    [Fact]
    public void ClearContents_WithAMinimumAgeKeepsAFolderHoldingARecentFile()
    {
        var recent = WriteFile(_folder, Path.Combine("setup", "payload.tmp"), TimeSpan.FromMinutes(5));
        var old = WriteFile(_folder, Path.Combine("setup", "stale.tmp"), TimeSpan.FromDays(3));
        Directory.SetLastWriteTimeUtc(Path.Combine(_folder, "setup"), DateTime.UtcNow - TimeSpan.FromDays(3));

        FolderCleaner.ClearContents(_folder, TimeSpan.FromHours(24));

        Assert.True(File.Exists(recent));
        Assert.False(File.Exists(old));
    }

    [Fact]
    public void ClearContents_WithAMinimumAgeRemovesAnOldEmptiedFolder()
    {
        WriteFile(_folder, Path.Combine("old-setup", "stale.tmp"), TimeSpan.FromDays(3));
        Directory.SetLastWriteTimeUtc(Path.Combine(_folder, "old-setup"), DateTime.UtcNow - TimeSpan.FromDays(3));

        FolderCleaner.ClearContents(_folder, TimeSpan.FromHours(24));

        Assert.False(Directory.Exists(Path.Combine(_folder, "old-setup")));
    }

    [Fact]
    public void ClearContents_IsZeroForAMissingFolder() =>
        Assert.Equal(0, FolderCleaner.ClearContents(Path.Combine(_root, "missing")));
}
