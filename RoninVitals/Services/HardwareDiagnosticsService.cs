using System.Globalization;
using System.Management;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Read-only checks of the PC's parts through WMI: what it is made of, the memory sticks, devices Windows shows with a problem,
/// and the battery. How each reading is judged is decided in the matching rules class, so only the reading happens here.
/// </summary>
public static class HardwareDiagnosticsService
{
    private const string WmiNamespace = @"root\wmi";

    /// <summary>The value Win32_PhysicalMemoryArray.Use has for the memory Windows runs from, as opposed to cache or video memory.</summary>
    private const int SystemMemoryUse = 3;

    public static CheckResult CheckHardwareSummary()
    {
        const string techCommand = "Get-CimInstance Win32_ComputerSystem, Win32_Processor, Win32_VideoController, Win32_BaseBoard, Win32_BIOS";
        try
        {
            var summary = ReadHardwareSummary();
            return HardwareSummaryRules.Judge(summary) with
            {
                TechCommand = techCommand,
                Tables = HardwareSummaryRules.BuildTables(summary, DateTime.Now),
            };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read what this PC is made of.", techCommand, CheckText.DescribeException(exception));
        }
    }

    public static CheckResult CheckInstalledMemory()
    {
        const string techCommand = "Get-CimInstance Win32_PhysicalMemory, Win32_PhysicalMemoryArray, Win32_ComputerSystem";
        try
        {
            var installation = ReadMemoryInstallation();
            return MemoryRules.JudgeInstalled(installation) with
            {
                TechCommand = techCommand,
                TechDetail = DescribeMemory(installation),
                Tables = MemoryRules.BuildInstalledTables(installation),
            };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the memory sticks.", techCommand, CheckText.DescribeException(exception));
        }
    }

    public static CheckResult CheckDeviceProblems()
    {
        const string techCommand = "Get-CimInstance Win32_PnPEntity | Where-Object ConfigManagerErrorCode -ne 0";
        try
        {
            var problems = Read(@"root\cimv2", "SELECT Name, PNPClass, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0",
                device => new DeviceProblem(
                    ReadText(device, "Name") is { Length: > 0 } name ? name : "Unknown device",
                    ReadText(device, "PNPClass") is { Length: > 0 } deviceClass ? deviceClass : null,
                    (int)(ReadNumber(device, "ConfigManagerErrorCode") ?? 0)));
            return DeviceProblemRules.Judge(problems) with
            {
                TechCommand = techCommand,
                TechDetail = DeviceProblemRules.DescribeProblems(problems),
                Tables = DeviceProblemRules.BuildTables(problems),
            };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the list of devices.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>A desktop has no battery, which is an answer rather than a problem.</summary>
    public static CheckResult CheckBattery()
    {
        const string techCommand = "Get-CimInstance -Namespace root\\wmi -ClassName BatteryStaticData, BatteryFullChargedCapacity, BatteryCycleCount";
        try
        {
            var batteries = Read(@"root\cimv2", "SELECT EstimatedChargeRemaining FROM Win32_Battery", battery => (int?)ReadNumber(battery, "EstimatedChargeRemaining"));
            if (batteries.Count == 0)
                return new CheckResult(CheckStatus.Pass, "This PC has no battery, so there is nothing to check here.", techCommand, "Win32_Battery returned no batteries.");

            var reading = ReadBattery(batteries);
            return BatteryRules.Judge(reading) with { TechCommand = techCommand, TechDetail = DescribeBattery(reading), Tables = BatteryRules.BuildTables(reading) };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the battery's wear.", techCommand, CheckText.DescribeException(exception));
        }
    }

    // ── Reading ────────────────────────────────────────────────────────────

    private sealed record ComputerFacts(string Maker, string Model, long MemoryBytes);

    private sealed record ProcessorFacts(string Name, int Cores, int Threads);

    private sealed record BoardFacts(string Maker, string Model);

    private sealed record BiosFacts(string Version, DateTime? Date);

    private sealed record MemoryArrayFacts(int Slots, int Use);

    private static HardwareSummary ReadHardwareSummary()
    {
        var computer = Read(@"root\cimv2", "SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem",
            system => new ComputerFacts(ReadText(system, "Manufacturer"), ReadText(system, "Model"), ReadNumber(system, "TotalPhysicalMemory") ?? 0)).FirstOrDefault();
        var processors = Read(@"root\cimv2", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor",
            processor => new ProcessorFacts(ReadText(processor, "Name"), (int)(ReadNumber(processor, "NumberOfCores") ?? 0), (int)(ReadNumber(processor, "NumberOfLogicalProcessors") ?? 0)));
        var graphics = Read(@"root\cimv2", "SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController",
            adapter => new GraphicsAdapterInfo(ReadText(adapter, "Name"), ReadText(adapter, "DriverVersion"), ReadDate(adapter, "DriverDate")));
        var board = Read(@"root\cimv2", "SELECT Manufacturer, Product FROM Win32_BaseBoard",
            baseBoard => new BoardFacts(ReadText(baseBoard, "Manufacturer"), ReadText(baseBoard, "Product"))).FirstOrDefault();
        var bios = Read(@"root\cimv2", "SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS",
            firmware => new BiosFacts(ReadText(firmware, "SMBIOSBIOSVersion"), ReadDate(firmware, "ReleaseDate"))).FirstOrDefault();

        return new HardwareSummary(
            ComputerMaker: computer?.Maker ?? string.Empty,
            ComputerModel: computer?.Model ?? string.Empty,
            Processor: processors.FirstOrDefault()?.Name ?? string.Empty,
            ProcessorCores: processors.Sum(processor => processor.Cores),
            ProcessorThreads: processors.Sum(processor => processor.Threads),
            UsableMemoryBytes: computer?.MemoryBytes ?? 0,
            Graphics: graphics.Where(adapter => adapter.Name.Length > 0 && !HardwareSummaryRules.IsVirtualAdapter(adapter.Name)).ToList(),
            BoardMaker: board?.Maker ?? string.Empty,
            BoardModel: board?.Model ?? string.Empty,
            BiosVersion: bios?.Version ?? string.Empty,
            BiosDate: bios?.Date);
    }

    private static MemoryInstallation ReadMemoryInstallation()
    {
        var modules = Read(@"root\cimv2", "SELECT DeviceLocator, BankLabel, Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, PartNumber FROM Win32_PhysicalMemory",
            stick => new MemoryModule(
                Slot: ReadText(stick, "DeviceLocator") is { Length: > 0 } locator ? locator : ReadText(stick, "BankLabel"),
                CapacityBytes: ReadNumber(stick, "Capacity") ?? 0,
                RatedMegahertz: (int?)ReadNumber(stick, "Speed"),
                RunningMegahertz: (int?)ReadNumber(stick, "ConfiguredClockSpeed"),
                MemoryTypeCode: (int?)ReadNumber(stick, "SMBIOSMemoryType"),
                PartNumber: ReadText(stick, "PartNumber")));

        var arrays = Read(@"root\cimv2", "SELECT MemoryDevices, Use FROM Win32_PhysicalMemoryArray",
            memoryArray => new MemoryArrayFacts((int)(ReadNumber(memoryArray, "MemoryDevices") ?? 0), (int)(ReadNumber(memoryArray, "Use") ?? 0)));
        var systemArrays = arrays.Where(memoryArray => memoryArray.Use == SystemMemoryUse).ToList();
        var slotCount = (systemArrays.Count > 0 ? systemArrays : arrays).Sum(memoryArray => memoryArray.Slots);

        var usable = Read(@"root\cimv2", "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", system => ReadNumber(system, "TotalPhysicalMemory") ?? 0).FirstOrDefault();
        return new MemoryInstallation(modules, slotCount, usable);
    }

    /// <summary>
    /// Adds the batteries up. The capacity classes live in root\wmi and exist only on a PC with a battery, so a missing class is
    /// reported as "doesn't say" rather than an error.
    /// </summary>
    private static BatteryReading ReadBattery(IReadOnlyList<int?> chargePercents)
    {
        var design = ReadWmiNumbers("SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity");
        var fullCharge = ReadWmiNumbers("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity");
        var cycles = ReadWmiNumbers("SELECT CycleCount FROM BatteryCycleCount", "CycleCount");

        return new BatteryReading(
            DesignCapacityMilliwattHours: design.Count > 0 ? design.Sum() : null,
            FullChargeCapacityMilliwattHours: fullCharge.Count > 0 ? fullCharge.Sum() : null,
            ChargeCycles: cycles.Count > 0 ? (int)cycles.Max() : null,
            ChargePercent: chargePercents.FirstOrDefault(percent => percent is not null));
    }

    private static List<long> ReadWmiNumbers(string query, string property)
    {
        try
        {
            return Read(WmiNamespace, query, row => ReadNumber(row, property)).Where(value => value is not null).Select(value => value!.Value).ToList();
        }
        catch (ManagementException exception) when (exception.ErrorCode is ManagementStatus.InvalidClass or ManagementStatus.NotSupported)
        {
            return [];
        }
    }

    private static string DescribeMemory(MemoryInstallation installation) =>
        $"{installation.Modules.Count} stick(s), {installation.SlotCount} slot(s), {installation.UsableBytes} bytes usable. " +
        string.Join("; ", installation.Modules.Select(module => $"{module.Slot}: {module.CapacityBytes} bytes, rated {module.RatedMegahertz} MHz, running {module.RunningMegahertz} MHz"));

    private static string DescribeBattery(BatteryReading reading) =>
        $"Designed {reading.DesignCapacityMilliwattHours} mWh, full charge {reading.FullChargeCapacityMilliwattHours} mWh, cycles {reading.ChargeCycles}, charge {reading.ChargePercent}%.";

    // ── WMI helpers ────────────────────────────────────────────────────────

    /// <summary>Runs a query and turns each row into a value, disposing every row, so callers never hold on to WMI objects.</summary>
    private static List<T> Read<T>(string scope, string query, Func<ManagementBaseObject, T> convert)
    {
        var results = new List<T>();
        using var searcher = new ManagementObjectSearcher(scope, query);
        foreach (ManagementBaseObject row in searcher.Get())
        {
            using (row) results.Add(convert(row));
        }
        return results;
    }

    private static string ReadText(ManagementBaseObject row, string property) => (row[property] as string)?.Trim() ?? string.Empty;

    private static long? ReadNumber(ManagementBaseObject row, string property) =>
        row[property] is { } value ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : null;

    /// <summary>WMI dates are text such as "20200701000000.000000+000". A value that doesn't parse is treated as not reported.</summary>
    private static DateTime? ReadDate(ManagementBaseObject row, string property)
    {
        if (row[property] is not string text || text.Length == 0) return null;
        try
        {
            return ManagementDateTimeConverter.ToDateTime(text);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
