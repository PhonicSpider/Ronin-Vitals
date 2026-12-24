using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>A kind of large store that is easy to forget about, with what to do about it.</summary>
public sealed record BigStoreKind(string Id, string Title, string Advice);

/// <summary>One file or folder of a store kind.</summary>
public sealed record BigStore(BigStoreKind Kind, DiskNode Node);

/// <summary>Finds virtual disks, mail data files, game libraries and node_modules folders anywhere in a finished scan. Read-only.</summary>
public static class BigStoreRules
{
    public static BigStoreKind LinuxDisks { get; } = new("linux-disks", "WSL and Docker disks",
        "These hold a whole Linux system or Docker's images and containers. Don't delete the file: remove what you don't need inside it (for Docker, docker system prune), then compact it.");

    public static BigStoreKind VirtualMachineDisks { get; } = new("vm-disks", "Virtual machine disks",
        "Each is the drive of a virtual machine. Remove a machine from the program that made it (Hyper-V, VMware, VirtualBox), not by deleting the file.");

    public static BigStoreKind MailData { get; } = new("outlook", "Outlook data files",
        "An .ost is a copy of a mailbox kept on the server. A .pst may be the only copy of that mail, so never delete one without checking.");

    public static BigStoreKind Games { get; } = new("games", "Game libraries",
        "Uninstall games from their launcher, which can also move them to another drive.");

    public static BigStoreKind NodeModules { get; } = new("node-modules", "node_modules folders",
        "Downloaded packages for JavaScript projects. A project you are not working on can lose this folder and get it back with npm install.");

    public static IReadOnlyList<BigStoreKind> Kinds { get; } = [LinuxDisks, VirtualMachineDisks, MailData, Games, NodeModules];

    /// <summary>Biggest first. Nothing inside a folder that is already listed is listed again, so no space is counted twice.</summary>
    public static List<BigStore> Find(DiskNode scanRoot, CancellationToken cancellationToken = default)
    {
        var found = new List<BigStore>();
        var pending = new Stack<DiskNode>([scanRoot]);
        var seen = 0;
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (++seen % 4096 == 0) cancellationToken.ThrowIfCancellationRequested();

            var kind = node.IsDirectory ? KindOfFolder(node) : KindOfFile(node);
            if (kind is not null)
            {
                if (node.SizeBytes > 0) found.Add(new BigStore(kind, node));
                continue;
            }

            foreach (var child in node.Children) pending.Push(child);
        }

        return found.OrderByDescending(store => store.Node.SizeBytes).ThenBy(store => store.Node.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static BigStoreKind? KindOfFile(DiskNode file) => Path.GetExtension(file.Name).ToLowerInvariant() switch
    {
        ".vhdx" when IsLinuxDisk(file) => LinuxDisks,
        ".vhdx" or ".vhd" or ".avhdx" or ".vmdk" or ".vdi" or ".qcow2" => VirtualMachineDisks,
        ".ost" or ".pst" => MailData,
        _ => null,
    };

    private static bool IsLinuxDisk(DiskNode file) =>
        file.Name.Equals("ext4.vhdx", StringComparison.OrdinalIgnoreCase)
        || file.Name.Equals("docker_data.vhdx", StringComparison.OrdinalIgnoreCase)
        || file.FullPath.Contains(@"\Docker\", StringComparison.OrdinalIgnoreCase)
        || file.FullPath.Contains(@"\AppData\Local\wsl\", StringComparison.OrdinalIgnoreCase);

    private static BigStoreKind? KindOfFolder(DiskNode folder)
    {
        // Matched on the path, so a scan that starts at the folder itself still recognises it.
        var path = Path.TrimEndingDirectorySeparator(folder.FullPath);
        if (Path.GetFileName(path).Equals("node_modules", StringComparison.OrdinalIgnoreCase)) return NodeModules;

        var isGameLibrary = path.EndsWith(@"\steamapps\common", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(@"\Program Files\Epic Games", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(@"\Program Files (x86)\GOG Galaxy\Games", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(@":\XboxGames", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(@":\Riot Games", StringComparison.OrdinalIgnoreCase);
        return isGameLibrary ? Games : null;
    }
}
