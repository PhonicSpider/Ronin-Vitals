using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RoninVitals.Analyzer;

/// <summary>
/// Which file on disk a path really is. Two paths with the same identity are hard links to one file. When Windows can't say,
/// the path stands in as the identity, so the file is simply treated as its own file.
/// </summary>
internal readonly record struct FileIdentity(uint VolumeSerialNumber, ulong FileIndex, string? FallbackPath = null)
{
    /// <summary>The identity of an open file, or null when Windows won't say.</summary>
    public static FileIdentity? Of(SafeFileHandle handle) =>
        GetFileInformationByHandle(handle, out var information)
            ? new FileIdentity(information.VolumeSerialNumber, ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow)
            : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);
}
