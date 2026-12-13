using System.IO;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Read-only check of the graphics card's temperature, fan and load, using NVIDIA's own tool (nvidia-smi, installed with the
/// driver). Windows shares no temperature for other makers' cards, so for those this says so instead of guessing. How the
/// readings are judged is decided in <see cref="GpuRules"/>.
/// </summary>
public static class GpuDiagnosticsService
{
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Newer drivers renamed the slowdown field; the old name is tried first because it works on both.</summary>
    private static readonly string[] SlowdownFieldNames = ["clocks_throttle_reasons.active", "clocks_event_reasons.active"];

    public static CheckResult CheckGraphicsCard()
    {
        const string techCommand = "nvidia-smi --query-gpu=name,temperature.gpu,fan.speed,utilization.gpu,power.draw,clocks_throttle_reasons.active --format=csv,noheader,nounits";
        var tool = FindNvidiaSmi();
        if (tool is null)
        {
            return new CheckResult(CheckStatus.Pass,
                "Windows doesn't share this graphics card's temperature or fan speed, and Vitals can only read it from an NVIDIA driver. The card maker's own app (AMD Software, or the Intel graphics app) shows it.",
                techCommand, "nvidia-smi.exe wasn't found in System32 or the NVIDIA program folder.");
        }

        ToolResult run = default!;
        foreach (var slowdownField in SlowdownFieldNames)
        {
            run = ProcessRunner.Run(tool, ["--query-gpu=name,temperature.gpu,fan.speed,utilization.gpu,power.draw," + slowdownField, "--format=csv,noheader,nounits"], ToolTimeout);
            if (run.Succeeded) break;
        }

        var readings = run.Succeeded ? GpuRules.ParseNvidiaSmi(run.Output) : [];
        if (readings.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the graphics card's temperature from its driver.", techCommand, run.TimedOut ? "Timed out." : string.IsNullOrEmpty(run.Error) ? run.Output : run.Error);

        return GpuRules.Judge(readings) with { TechCommand = techCommand, TechDetail = run.Output, Tables = GpuRules.BuildTables(readings) };
    }

    /// <summary>
    /// Only the two places NVIDIA installs the tool are used, never a bare name: Windows looks in the app's own folder first
    /// for a bare name, and a program that runs as administrator mustn't run something dropped there.
    /// </summary>
    internal static string? FindNvidiaSmi() =>
        new[]
        {
            Path.Combine(SystemTools.NativeSystemDirectory, "nvidia-smi.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
        }.FirstOrDefault(File.Exists);
}
