using System.IO;
using System.Text;
using RoninVitals.Analyzer;

namespace RoninVitals.Services.Admin;

/// <summary>A scanned tree as bytes on the pipe: each item followed by its children. Walked without recursion, as trees can be deep.</summary>
internal static class DiskTreeWire
{
    private const int BufferBytes = 1 << 16;
    private const byte Directory = 1, Link = 2, Unreadable = 4, Unlisted = 8;

    public static void Write(Stream stream, DiskNode root)
    {
        // Not disposed: that would close the pipe.
        var buffer = new BufferedStream(stream, BufferBytes);
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        writer.Write(root.FullPath);

        var pending = new Stack<DiskNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            writer.Write(node.Name);
            writer.Write((byte)((node.IsDirectory ? Directory : 0) | (node.IsLink ? Link : 0) | (node.WasUnreadable ? Unreadable : 0) | (node.HasUnlistedContents ? Unlisted : 0)));
            writer.Write((int)node.Attributes);
            writer.Write(node.SizeBytes);
            writer.Write(node.LengthBytes);
            writer.Write(node.LastWriteUtc.Ticks);
            writer.Write(node.Children.Count);
            for (var index = node.Children.Count - 1; index >= 0; index--) pending.Push(node.Children[index]);
        }

        writer.Flush();
        buffer.Flush();
    }

    /// <summary>Reads exactly what <see cref="Write"/> sent: nothing follows a tree until the next request.</summary>
    public static DiskNode Read(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new BinaryReader(new BufferedStream(stream, BufferBytes), Encoding.UTF8, leaveOpen: true);
        var rootPath = reader.ReadString();

        var root = ReadOne(reader, parent: null, rootPath, out var rootChildren);
        var open = new Stack<(DiskNode Node, int Left)>();
        open.Push((root, rootChildren));
        while (open.Count > 0)
        {
            var (parent, left) = open.Pop();
            if (left == 0) continue;

            cancellationToken.ThrowIfCancellationRequested();
            open.Push((parent, left - 1));
            var node = ReadOne(reader, parent, fullPath: null, out var children);
            parent.Children.Add(node);
            open.Push((node, children));
        }

        return root;
    }

    private static DiskNode ReadOne(BinaryReader reader, DiskNode? parent, string? fullPath, out int children)
    {
        var name = reader.ReadString();
        var flags = reader.ReadByte();
        var node = new DiskNode
        {
            Name = name,
            FullPath = fullPath ?? Path.Combine(parent!.FullPath, name),
            IsDirectory = (flags & Directory) != 0,
            IsLink = (flags & Link) != 0,
            WasUnreadable = (flags & Unreadable) != 0,
            HasUnlistedContents = (flags & Unlisted) != 0,
            Attributes = (FileAttributes)reader.ReadInt32(),
            SizeBytes = reader.ReadInt64(),
            Parent = parent,
        };
        node.LengthBytes = reader.ReadInt64();
        node.LastWriteUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
        children = reader.ReadInt32();
        return node;
    }
}
