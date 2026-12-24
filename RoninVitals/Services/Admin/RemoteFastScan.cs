using System.IO;
using RoninVitals.Analyzer;

namespace RoninVitals.Services.Admin;

/// <summary>The NTFS fast scan when the app is not elevated: the helper scans the whole drive and sends the tree back.</summary>
internal sealed class RemoteFastScan(AdminSession session)
{
    public Task<DiskNode> ScanAsync(string rootPath, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            DiskNode? tree = null;
            var follow = new AdminFollow(
                update =>
                {
                    if (update.Count is { } count) progress?.Report(new ScanProgress(count, 0, rootPath));
                    else writeLog(update.Progress!);
                },
                stream => tree = DiskTreeWire.Read(stream, cancellationToken),
                cancellationToken);
            var reply = session.Run(AdminJobs.FastScan, Path.GetPathRoot(rootPath), follow);

            cancellationToken.ThrowIfCancellationRequested();
            if (tree is null)
                throw new InvalidOperationException(reply.Error == AdminReply.Declined ? "The administrator prompt was declined." : reply.Error ?? "The helper couldn't scan the drive.");
            return Under(tree, rootPath);
        }, cancellationToken);

    /// <summary>The part of a whole-drive tree at <paramref name="path"/>, made into a tree of its own.</summary>
    internal static DiskNode Under(DiskNode driveRoot, string path)
    {
        var node = driveRoot;
        var below = path[(Path.GetPathRoot(path)?.Length ?? 0)..];
        foreach (var name in below.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            node = node.Children.FirstOrDefault(child => child.IsDirectory && child.Name == name)
                ?? node.Children.FirstOrDefault(child => child.IsDirectory && child.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new DirectoryNotFoundException($"{path} wasn't found in the scan.");
        }

        node.Parent = null;
        return node;
    }
}
