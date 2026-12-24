using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// Clears a copy from the top of a drive once it has been installed into a folder of its own. Only files the new copy also has
/// are deleted, so nothing else kept on the drive is ever touched.
/// </summary>
internal static class DriveRootMove
{
    public static void Run(string oldRoot, string newRoot)
    {
        MoveData(Path.Combine(oldRoot, "Data"), Path.Combine(newRoot, "Data"));

        var oldApp = Path.Combine(oldRoot, AppLayout.AppFolderName);
        var newApp = Path.Combine(newRoot, AppLayout.AppFolderName);
        if (IsPlainFolder(oldApp))
        {
            foreach (var file in Directory.GetFiles(newApp, "*", SearchOption.AllDirectories))
                File.Delete(Path.Combine(oldApp, Path.GetRelativePath(newApp, file)));
            RemoveEmptyFolders(oldApp);
        }

        File.Delete(Path.Combine(oldRoot, "portable.txt"));
    }

    private static void MoveData(string from, string to)
    {
        if (!IsPlainFolder(from)) return;

        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (!File.Exists(target)) File.Move(file, target);
        }

        RemoveEmptyFolders(from);
    }

    private static bool IsPlainFolder(string path) =>
        new DirectoryInfo(path) is { Exists: true } folder && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static void RemoveEmptyFolders(string folder)
    {
        if (!IsPlainFolder(folder)) return;

        foreach (var child in Directory.GetDirectories(folder)) RemoveEmptyFolders(child);
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}
