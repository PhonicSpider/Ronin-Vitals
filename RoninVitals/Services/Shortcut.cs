using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace RoninVitals.Services;

/// <summary>Writes a Windows shortcut. Declared this way so it works in the natively compiled launcher.</summary>
internal static partial class Shortcut
{
    private const uint InProcess = 1;

    public static void Create(string shortcut, string target, string workingFolder)
    {
        var clsid = new Guid("00021401-0000-0000-C000-000000000046");
        var iid = typeof(IShellLinkW).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(in clsid, 0, InProcess, in iid, out var pointer));
        try
        {
            var link = (IShellLinkW)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None);
            link.SetWorkingDirectory(workingFolder);
            link.SetPath(target);
            ((IPersistFile)link).Save(shortcut, remember: true);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    // Windows finds each method by its position, so those before the ones used have to be declared too.
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        void GetPath(nint file, int length, nint findData, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription(nint name, int length);
        void SetDescription(string name);
        void GetWorkingDirectory(nint folder, int length);
        void SetWorkingDirectory(string folder);
        void GetArguments(nint arguments, int length);
        void SetArguments(string arguments);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(nint path, int length, out int index);
        void SetIconLocation(string path, int index);
        void SetRelativePath(string path, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath(string file);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    internal partial interface IPersistFile
    {
        void GetClassID(out Guid clsid);
        [PreserveSig] int IsDirty();
        void Load(string file, uint mode);
        void Save(string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
    }
}
