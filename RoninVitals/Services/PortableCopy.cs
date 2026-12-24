using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// A copy run from its own drive says so with a marker file beside the program, and keeps what it saves in a <c>Data</c> folder
/// there, so nothing has to be copied off or cleaned up on the PC it was used on.
/// </summary>
internal static class PortableCopy
{
    private const string MarkerFileName = "portable.txt";
    private const string DataFolderName = "Data";

    private static readonly Lazy<string?> ThisCopy = new(() => DataFolder(AppLayout.Root(Path.GetDirectoryName(Environment.ProcessPath))));

    /// <summary>Null when <paramref name="root"/> isn't a portable copy, or its data folder is a link to somewhere else.</summary>
    public static string? DataFolder(string? root)
    {
        if (root is null || !File.Exists(Path.Combine(root, MarkerFileName))) return null;

        var data = new DirectoryInfo(Path.Combine(root, DataFolderName));
        return data.Exists && data.Attributes.HasFlag(FileAttributes.ReparsePoint) ? null : data.FullName;
    }

    /// <summary><paramref name="name"/> in this copy's data folder, or <paramref name="usual"/> when it isn't portable.</summary>
    public static string Place(string usual, string name) => ThisCopy.Value is { } data ? Path.Combine(data, name) : usual;
}
