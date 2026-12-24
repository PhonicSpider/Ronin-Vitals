using System.IO;
using System.Runtime.InteropServices;

namespace RoninVitals.Analyzer;

/// <summary>
/// The space a file takes on this PC, which can be far less than its length for online-only, compressed and sparse files.
/// Only those are asked about, so an ordinary scan makes no extra call per file. Asking does not download anything.
/// </summary>
internal static class SizeOnDisk
{
    private const int LongPathLength = 260;
    private const uint Failed = 0xFFFFFFFF;

    // FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS.
    private const FileAttributes CanTakeLess =
        FileAttributes.Compressed | FileAttributes.SparseFile | FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    public static long Of(string path, long length, FileAttributes attributes) => Of(path, length, attributes, Ask);

    internal static long Of(string path, long length, FileAttributes attributes, Func<string, long?> ask)
    {
        if ((attributes & CanTakeLess) == 0) return length;

        var findable = path.Length >= LongPathLength && !path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\" + path : path;
        return ask(findable) ?? length;
    }

    private static long? Ask(string path)
    {
        var low = GetCompressedFileSize(path, out var high);
        if (low == Failed && Marshal.GetLastWin32Error() != 0) return null;
        return ((long)high << 32) | low;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetCompressedFileSizeW")]
    private static extern uint GetCompressedFileSize(string path, out uint sizeHigh);
}
