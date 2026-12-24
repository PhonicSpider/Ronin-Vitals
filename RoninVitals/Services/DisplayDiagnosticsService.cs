using System.Management;
using System.Runtime.InteropServices;
using RoninVitals.Models;

namespace RoninVitals.Services;

public static class DisplayDiagnosticsService
{
    private const int AttachedToDesktop = 1;
    private const int CurrentSettings = -1;

    public static CheckResult CheckRefreshRate()
    {
        const string techCommand = "EnumDisplaySettings (current mode against the modes offered at the same resolution)";
        var screens = ReadScreens();
        var detail = screens.Count == 0 ? "No active screens listed." : string.Join("; ", screens.Select(screen => $"{screen.Screen}: {screen.CurrentHertz} of {screen.HighestHertz} Hz"));
        return DisplayRules.JudgeRefreshRates(screens) with { TechCommand = techCommand, TechDetail = detail };
    }

    public static CheckResult CheckGraphicsDriver()
    {
        const string techCommand = "Get-CimInstance Win32_VideoController | Select Name,DriverVersion,DriverDate";
        try
        {
            var drivers = new List<GraphicsDriver>();
            using var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController");
            foreach (ManagementObject card in searcher.Get())
            {
                // Only real hardware: virtual and remote-desktop adapters aren't on the PCI bus.
                if (card["PNPDeviceID"] is not string id || !id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) continue;
                drivers.Add(new GraphicsDriver(
                    card["Name"] as string ?? "Graphics card",
                    card["DriverVersion"] as string ?? string.Empty,
                    card["DriverDate"] is string date ? ManagementDateTimeConverter.ToDateTime(date) : null));
            }

            var detail = drivers.Count == 0 ? "No PCI graphics card listed." : string.Join("; ", drivers.Select(driver => $"{driver.Name} {driver.Version} ({driver.Date:yyyy-MM-dd})"));
            return DisplayRules.JudgeDrivers(drivers, DateTime.Now) with { TechCommand = techCommand, TechDetail = detail, Tables = DisplayRules.BuildDriverTables(drivers) };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the graphics driver.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static List<DisplayMode> ReadScreens()
    {
        var screens = new List<DisplayMode>();
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (uint index = 0; EnumDisplayDevices(null, index, ref device, 0); index++)
        {
            if ((device.StateFlags & AttachedToDesktop) == 0) continue;

            var current = NewMode();
            if (!EnumDisplaySettings(device.DeviceName, CurrentSettings, ref current)) continue;

            var highest = current.DisplayFrequency;
            var offered = NewMode();
            for (var mode = 0; EnumDisplaySettings(device.DeviceName, mode, ref offered); mode++)
            {
                if (offered.PelsWidth == current.PelsWidth && offered.PelsHeight == current.PelsHeight)
                    highest = Math.Max(highest, offered.DisplayFrequency);
            }

            screens.Add(new DisplayMode($"Screen {screens.Count + 1}", current.DisplayFrequency, highest));
        }
        return screens;
    }

    private static DevMode NewMode() => new() { Size = (short)Marshal.SizeOf<DevMode>() };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice found, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string device, int mode, ref DevMode settings);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    // DEVMODEW, display layout.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion;
        public short DriverVersion;
        public short Size;
        public short DriverExtra;
        public int Fields;
        public int PositionX;
        public int PositionY;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel;
        public int PelsWidth;
        public int PelsHeight;
        public int DisplayFlags;
        public int DisplayFrequency;
        public int ICMMethod;
        public int ICMIntent;
        public int MediaType;
        public int DitherType;
        public int Reserved1;
        public int Reserved2;
        public int PanningWidth;
        public int PanningHeight;
    }
}
