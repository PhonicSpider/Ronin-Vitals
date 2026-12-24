namespace RoninVitals.Services;

/// <summary>One program's use of one graphics engine, as Windows names and counts it.</summary>
public sealed record GpuEngineReading(string InstanceName, double Percent);

/// <summary>Turns Windows' per-program, per-engine figures into one load figure, the way Task Manager does.</summary>
public static class GpuLoadRules
{
    /// <summary>
    /// The busiest engine of the busiest card: programs sharing an engine are added up, engines are not. Null when there is
    /// nothing to read. An instance name reads "pid_N_luid_A_B_phys_N_eng_N_engtype_X".
    /// </summary>
    public static double? BusiestPercent(IEnumerable<GpuEngineReading> readings)
    {
        var engines = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var reading in readings)
        {
            var card = reading.InstanceName.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
            if (card < 0) continue;

            var engine = reading.InstanceName[card..];
            engines[engine] = engines.GetValueOrDefault(engine) + reading.Percent;
        }

        return engines.Count == 0 ? null : Math.Clamp(engines.Values.Max(), 0, 100);
    }
}
