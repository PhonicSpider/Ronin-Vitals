using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoninVitals.Services;

public sealed record InstallFile(string Path, long Size, string Sha256);

/// <summary>Every file a release put in the app folder. It is built into the signed launcher, so the launcher's signature covers it.</summary>
public sealed record InstallManifest(string Version, IReadOnlyList<InstallFile> Files)
{
    private const int HashLength = 64;

    /// <summary>Null when the list can't be read, is empty, or names anything outside the folder.</summary>
    public static InstallManifest? Parse(string json)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize(json, InstallManifestJson.Default.InstallManifest);
            return manifest is { Version: not null, Files.Count: > 0 } && manifest.Files.All(IsUsable) ? manifest : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsUsable(InstallFile file) =>
        file is { Path.Length: > 0, Sha256.Length: HashLength, Size: >= 0 }
        && !System.IO.Path.IsPathRooted(file.Path) && !file.Path.Split('/', '\\').Contains("..") && !file.Path.Contains(':');
}

/// <summary>Built at compile time, because the natively compiled launcher can't work it out while running.</summary>
[JsonSerializable(typeof(InstallManifest))]
internal sealed partial class InstallManifestJson : JsonSerializerContext;

internal enum InstallFault { Missing, Changed, Linked }

internal sealed record InstallProblem(string Path, InstallFault Fault);

/// <summary>What the check found. The files it passed stay open, so they can't be swapped, until this is disposed.</summary>
internal sealed class InstallCheckResult(IReadOnlyList<InstallProblem> problems, IReadOnlyList<FileStream> held) : IDisposable
{
    public IReadOnlyList<InstallProblem> Problems { get; } = problems;

    public void Dispose()
    {
        foreach (var file in held) file.Dispose();
    }
}

internal static class InstallCheck
{
    /// <summary>
    /// Checks the files the release shipped, and only those. Anything else in the folder is left alone: add-ons have their own
    /// folder and their own signature check.
    /// </summary>
    public static InstallCheckResult Run(string appFolder, InstallManifest manifest, IProgress<double>? progress = null)
    {
        var problems = new List<InstallProblem>();
        var held = new List<FileStream>();
        var root = System.IO.Path.GetFullPath(appFolder);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = Math.Max(1, manifest.Files.Sum(file => file.Size));
        long done = 0;

        foreach (var file in manifest.Files)
        {
            var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, file.Path));
            for (var folder = System.IO.Path.GetDirectoryName(path); folder is not null && folder.Length >= root.Length; folder = System.IO.Path.GetDirectoryName(folder))
                folders.Add(folder);

            CheckFile(path, file, held, problems);
            done += file.Size;
            progress?.Report((double)done / total);
        }

        // A link would let the folder's contents be changed from somewhere else after they were checked.
        foreach (var folder in folders)
        {
            var info = new DirectoryInfo(folder);
            if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                problems.Add(new(System.IO.Path.GetRelativePath(root, folder), InstallFault.Linked));
        }

        return new InstallCheckResult(problems, held);
    }

    private static void CheckFile(string path, InstallFile file, List<FileStream> held, List<InstallProblem> problems)
    {
        if (!File.Exists(path))
        {
            problems.Add(new(file.Path, InstallFault.Missing));
            return;
        }

        if (FileGuard.TryHold(path) is not { } stream)
        {
            problems.Add(new(file.Path, InstallFault.Changed));
            return;
        }

        held.Add(stream);
        if (stream.Length != file.Size || !Convert.ToHexString(SHA256.HashData(stream)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            problems.Add(new(file.Path, InstallFault.Changed));
    }
}
