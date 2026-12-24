using System.Runtime.InteropServices;
using RoninVitals.Models;

namespace RoninVitals.Services;

public static class AudioDiagnosticsService
{
    private const string TechCommand = "Windows Core Audio: default playback device, mute and volume";
    private const int NoSuchDevice = unchecked((int)0x80070490);

    public static CheckResult CheckDefaultOutput()
    {
        try
        {
            var output = ReadDefaultOutput();
            var detail = output is null ? "No default playback device." : $"{output.Name}: muted = {output.IsMuted}, volume = {output.VolumePercent}%.";
            return AudioRules.JudgeOutput(output) with { TechCommand = TechCommand, TechDetail = detail };
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't ask Windows about your sound output.", TechCommand, CheckText.DescribeException(exception));
        }
    }

    private static AudioOutput? ReadDefaultOutput()
    {
        const int render = 0, multimedia = 1, allContexts = 23;
        var enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumeratorClass();
        var found = enumerator.GetDefaultAudioEndpoint(render, multimedia, out var device);
        if (found == NoSuchDevice) return null;
        Marshal.ThrowExceptionForHR(found);

        var volumeId = typeof(IAudioEndpointVolume).GUID;
        Marshal.ThrowExceptionForHR(device.Activate(ref volumeId, allContexts, IntPtr.Zero, out var activated));
        var volume = (IAudioEndpointVolume)activated;
        Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out var level));
        Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));

        return new AudioOutput(ReadName(device), muted, (int)Math.Round(level * 100));
    }

    private static string ReadName(IMMDevice device)
    {
        const int readOnly = 0;
        const ushort unicodeString = 31;
        const string fallback = "the default device";
        var friendlyName = new PropertyKey { FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), PropertyId = 14 };
        if (device.OpenPropertyStore(readOnly, out var store) != 0 || store.GetValue(ref friendlyName, out var value) != 0) return fallback;
        try
        {
            return value.Type == unicodeString ? Marshal.PtrToStringUni(value.Pointer) ?? fallback : fallback;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr Pointer;
        public IntPtr Extra;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private sealed class MMDeviceEnumeratorClass;

    // Members are in vtable order; the unused ones only hold their slot.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid interfaceId, int classContext, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object activated);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount();
        void GetAt();
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar();
        void GetMasterVolumeLevel();
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        void SetMute();
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
