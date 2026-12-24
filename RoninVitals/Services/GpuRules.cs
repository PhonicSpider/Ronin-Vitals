using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>What a graphics card reported about itself. Anything the card doesn't report is null.</summary>
public sealed record GpuReading(string Name, int? TemperatureCelsius, int? FanPercent, int? LoadPercent, double? PowerWatts, long ThrottleReasons);

/// <summary>
/// Reads and judges a graphics card's temperature, fan and load, with no machine access so it can be tested with sample data.
/// Many cards switch their fans off completely while cool, so a fan at 0% only matters when the card is hot.
/// </summary>
public static class GpuRules
{
    /// <summary>The fields asked of nvidia-smi, in the order <see cref="ParseNvidiaSmi"/> reads them.</summary>
    public const string NvidiaQueryFields = "name,temperature.gpu,fan.speed,utilization.gpu,power.draw,clocks_throttle_reasons.active";

    public const int HotCelsius = 88;
    public const int WarmCelsius = 80;
    public const int WarmAtRestCelsius = 65;
    public const int RestingLoadPercent = 15;
    public const int FanStoppedHotCelsius = 70;
    public const int LoudFanPercent = 85;
    public const int LoudFanMaxLoadPercent = 30;

    private const long ThermalSlowdownFlags = 0x20 | 0x40;
    private const long HardwareSlowdownFlags = 0x08 | 0x80;

    /// <summary>One card per line of <c>--format=csv,noheader,nounits</c> output. Lines that aren't readings are ignored.</summary>
    public static IReadOnlyList<GpuReading> ParseNvidiaSmi(string output)
    {
        var readings = new List<GpuReading>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split(',', StringSplitOptions.TrimEntries);
            if (fields.Length < 6 || fields[0].Length == 0 || fields[0].StartsWith('[')) continue;

            readings.Add(new GpuReading(
                Name: fields[0],
                TemperatureCelsius: ReadNumber(fields[1]) is { } temperature ? (int)temperature : null,
                FanPercent: ReadNumber(fields[2]) is { } fan ? (int)fan : null,
                LoadPercent: ReadNumber(fields[3]) is { } load ? (int)load : null,
                PowerWatts: ReadNumber(fields[4]),
                ThrottleReasons: ReadHex(fields[5])));
        }
        return readings;
    }

    public static bool IsThermalSlowdown(long reasons) => (reasons & ThermalSlowdownFlags) != 0;

    public static bool IsHardwareSlowdown(long reasons) => (reasons & HardwareSlowdownFlags) != 0;

    /// <summary>The worst finding across all cards. A card that reports no temperature isn't blamed for anything.</summary>
    public static CheckResult NoReadingTool() => new(CheckStatus.NotChecked,
        "Windows doesn't share this graphics card's temperature or fan speed, and Vitals can only read it from an NVIDIA driver. The card maker's own app (AMD Software, or the Intel graphics app) shows it.");

    public static CheckResult Judge(IReadOnlyList<GpuReading> gpus)
    {
        var judged = gpus.Select(JudgeOne).ToList();
        var worst = judged.OrderByDescending(result => CheckStatusSeverity.Of(result.Status)).First();
        if (worst.Status != CheckStatus.Pass || judged.Count == 1) return worst;

        return new CheckResult(CheckStatus.Pass, string.Join(" ", judged.Select(result => result.ResultText)));
    }

    private static CheckResult JudgeOne(GpuReading gpu)
    {
        var name = gpu.Name;
        if (gpu.TemperatureCelsius is not { } temperature)
            return new CheckResult(CheckStatus.NotChecked, $"{name} doesn't report a temperature to Windows.");

        var load = gpu.LoadPercent;
        var isResting = load is < RestingLoadPercent;

        if (IsThermalSlowdown(gpu.ThrottleReasons))
            return new CheckResult(CheckStatus.Bad, $"{name} is being slowed down right now to keep it from overheating ({temperature} °C).");
        if (temperature >= HotCelsius)
            return new CheckResult(CheckStatus.Bad, $"{name} is running very hot: {temperature} °C.");
        if (gpu.FanPercent == 0 && temperature >= FanStoppedHotCelsius)
            return new CheckResult(CheckStatus.Bad, $"{name} is {temperature} °C but its fan isn't turning. A stopped fan on a hot card needs attention before it is damaged.");
        if (temperature >= WarmCelsius)
            return new CheckResult(CheckStatus.Warn, $"{name} is running hot: {temperature} °C.");
        if (IsHardwareSlowdown(gpu.ThrottleReasons))
            return new CheckResult(CheckStatus.Warn, $"{name} is being held back right now by a hardware heat or power limit.");
        if (isResting && temperature >= WarmAtRestCelsius)
            return new CheckResult(CheckStatus.Warn, $"{name} is {temperature} °C while barely working ({load}% busy), which is warm for a card at rest. Dust or poor airflow is the usual cause.");
        if (gpu.FanPercent >= LoudFanPercent && load is <= LoudFanMaxLoadPercent)
            return new CheckResult(CheckStatus.Warn, $"{name}'s fan is running at {gpu.FanPercent}% while the card is only {load}% busy, which is likely why the PC sounds loud.");

        var fan = gpu.FanPercent switch
        {
            null => "fan speed not reported",
            0 => "fan off (normal for a cool card)",
            _ => $"fan at {gpu.FanPercent}%",
        };
        return new CheckResult(CheckStatus.Pass, $"{name} looks fine: {temperature} °C, {fan}, {(load is null ? "load not reported" : $"{load}% busy")}.");
    }

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<GpuReading> gpus)
    {
        if (gpus.Count == 0) return [];

        var rows = gpus.Select(gpu => new ReportRow(
            [
                gpu.Name,
                gpu.TemperatureCelsius is { } temperature ? $"{temperature} °C" : "Not reported",
                gpu.FanPercent is { } fan ? $"{fan}%" : "Not reported",
                gpu.LoadPercent is { } load ? $"{load}%" : "Not reported",
                gpu.PowerWatts is { } power ? $"{power:0.#} W" : "Not reported",
            ],
            JudgeOne(gpu).Status == CheckStatus.Pass ? ReportRowEmphasis.Normal : ReportRowEmphasis.Notable)).ToList();

        return [new ReportTable("Graphics card readings", ["Graphics card", "Temperature", "Fan", "Busy", "Power use"], rows,
            Note: "Read from the card's own driver at this moment. A card at rest often has its fan switched off on purpose.")];
    }

    private static double? ReadNumber(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static long ReadHex(string text) =>
        text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && long.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
