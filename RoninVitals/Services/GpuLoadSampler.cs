using System.ComponentModel;
using System.Diagnostics;

namespace RoninVitals.Services;

/// <summary>
/// Live GPU load from the Windows "GPU Engine" counters, which cover every maker. Reading them takes far longer than the other
/// vitals, so it happens off the UI thread: <see cref="Sample"/> returns the last figure and starts the next read when one is due.
/// </summary>
public sealed class GpuLoadSampler
{
    private readonly TimeSpan _readEvery;
    private readonly Func<IReadOnlyList<GpuEngineReading>?> _read;
    private readonly Stopwatch _sinceRead = new();
    private volatile VitalSample _latest = new(0, "Checking");

    public GpuLoadSampler() : this(new CounterReader().Read, TimeSpan.FromSeconds(2))
    {
    }

    internal GpuLoadSampler(Func<IReadOnlyList<GpuEngineReading>?> read, TimeSpan readEvery = default)
    {
        _read = read;
        _readEvery = readEvery;
    }

    /// <summary>The read in progress, or a finished task.</summary>
    internal Task Refreshing { get; private set; } = Task.CompletedTask;

    public VitalSample Sample()
    {
        var due = !_sinceRead.IsRunning || _sinceRead.Elapsed >= _readEvery;
        if (due && Refreshing.IsCompleted)
        {
            _sinceRead.Restart();
            Refreshing = Task.Run(Refresh);
        }

        return _latest;
    }

    private void Refresh()
    {
        double? percent = null;
        var problem = "Windows has no graphics counters on this PC. A current graphics driver is needed to report them.";
        try
        {
            if (_read() is { } readings) percent = GpuLoadRules.BusiestPercent(readings);
        }
        catch (UnauthorizedAccessException)
        {
            problem = "Windows refused access to the graphics counters for this account.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or FormatException)
        {
            problem = $"The graphics counters couldn't be read and may be damaged: {exception.Message}";
        }

        _latest = percent is { } load ? new VitalSample(load, $"{load:0}%") : new VitalSample(0, "Not available", problem);
    }

    /// <summary>A load is a rate, so each read is compared with the one before.</summary>
    private sealed class CounterReader
    {
        private Dictionary<string, CounterSample> _previous = [];

        public IReadOnlyList<GpuEngineReading>? Read()
        {
            if (_previous.Count == 0)
            {
                _previous = ReadSamples();
                if (_previous.Count == 0) return null;
                Thread.Sleep(500);
            }

            var current = ReadSamples();
            var readings = current
                .Where(pair => _previous.ContainsKey(pair.Key))
                .Select(pair => new GpuEngineReading(pair.Key, CounterSample.Calculate(_previous[pair.Key], pair.Value)))
                .ToList();
            _previous = current;
            return readings;
        }

        private static Dictionary<string, CounterSample> ReadSamples()
        {
            var samples = new Dictionary<string, CounterSample>();
            if (new PerformanceCounterCategory("GPU Engine").ReadCategory()["Utilization Percentage"] is not { } counter) return samples;

            foreach (InstanceData instance in counter.Values) samples[instance.InstanceName] = instance.Sample;
            return samples;
        }
    }
}
