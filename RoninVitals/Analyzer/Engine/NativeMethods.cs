using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RoninVitals.Analyzer;

/// <summary>The Windows calls the fast scan needs. Read-only: the volume is opened for reading and nothing is written.</summary>
internal static class NativeMethods
{
    internal const uint GenericRead = 0x80000000;
    internal const uint FileShareRead = 0x00000001;
    internal const uint FileShareWrite = 0x00000002;
    internal const uint OpenExisting = 3;
    internal const uint FileFlagBackupSemantics = 0x02000000;
    internal const uint FileAttributeDirectory = 0x00000010;
    internal const uint FsctlEnumUsnData = 0x900B3;
    internal const int ErrorHandleEof = 38;

    /// <summary>Tells the kernel where to start reading the file table and which update range to include.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MftEnumData
    {
        public ulong StartFileReferenceNumber;
        public long LowUsn;
        public long HighUsn;
    }

    /// <summary>The fixed part of each record returned. The file name follows it in memory, at <see cref="FileNameOffset"/>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct UsnRecordV2
    {
        public uint RecordLength;
        public ushort MajorVersion;
        public ushort MinorVersion;
        public ulong FileReferenceNumber;
        public ulong ParentFileReferenceNumber;
        public long Usn;
        public long TimeStamp;
        public uint Reason;
        public uint SourceInfo;
        public uint SecurityId;
        public uint FileAttributes;
        public ushort FileNameLength;
        public ushort FileNameOffset;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint controlCode,
        ref MftEnumData inputBuffer,
        int inputBufferSize,
        IntPtr outputBuffer,
        int outputBufferSize,
        out uint bytesReturned,
        IntPtr overlapped);
}
