using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

/// <summary>One line of the widget: a name, a figure, a bar, and the reason when there is no figure.</summary>
public partial class WidgetRowViewModel(string label, string brushKey, Func<VitalSample> sample) : ObservableObject
{
    public string Label { get; } = label;
    public string BrushKey { get; } = brushKey;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AccessibleName))] private string _valueText = string.Empty;
    [ObservableProperty] private double _percent;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasProblem), nameof(AccessibleName))] private string? _problem;

    public bool HasProblem => Problem is not null;

    public string AccessibleName => HasProblem ? $"{Label}: {ValueText}. {Problem}" : $"{Label}: {ValueText}";

    public override string ToString() => AccessibleName;

    public void Sample()
    {
        var reading = sample();
        ValueText = reading.DisplayText;
        Percent = reading.Problem is null ? Math.Clamp(reading.GaugeValue, 0, 100) : 0;
        Problem = reading.Problem;
    }
}

public partial class WidgetViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<string>> _driveNames;
    private readonly Func<string, VitalSample> _sampleDrive;
    private readonly Func<string> _uptime;
    private readonly Action _backToFull;
    private readonly Action _close;

    public WidgetViewModel(IReadOnlyList<WidgetRowViewModel> gauges, Func<IReadOnlyList<string>> driveNames,
        Func<string, VitalSample> sampleDrive, Func<string> uptime, Action backToFull, Action close, bool keepsAdmin = false)
    {
        Gauges = gauges;
        _driveNames = driveNames;
        _sampleDrive = sampleDrive;
        _uptime = uptime;
        _backToFull = backToFull;
        _close = close;
        KeepsAdmin = keepsAdmin;
        Sample();
    }

    public static WidgetViewModel ForThisPc(Action backToFull, Action close, bool keepsAdmin)
    {
        var metrics = new SystemMetricsService();
        var gpu = new GpuLoadSampler();
        return new WidgetViewModel(
        [
            new("Network", "Vitals.Blue.Brush", metrics.SampleNetwork),
            new("CPU", "Vitals.Teal.Brush", metrics.SampleCpu),
            new("RAM", "Vitals.Yellow.Brush", metrics.SampleRam),
            new("GPU", "Vitals.Green.Brush", gpu.Sample),
        ], metrics.GetFixedDriveNames, metrics.SampleDrive, metrics.SampleUptimeText, backToFull, close, keepsAdmin);
    }

    public IReadOnlyList<WidgetRowViewModel> Gauges { get; }

    public ObservableCollection<WidgetRowViewModel> Drives { get; } = [];

    /// <summary>True when the whole app was started as administrator, which widget mode can't give up.</summary>
    public bool KeepsAdmin { get; }

    [ObservableProperty] private string _uptimeText = string.Empty;

    /// <summary>Something that went wrong with the widget itself, such as not being able to remember its place.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNotice))] private string? _notice;

    public bool HasNotice => Notice is not null;

    public void Sample()
    {
        UptimeText = _uptime();
        AddNewDrives();
        foreach (var row in Gauges) row.Sample();
        foreach (var row in Drives) row.Sample();
    }

    /// <summary>A drive plugged in gets a line. One pulled out keeps its line, which says why it has no figure.</summary>
    private void AddNewDrives()
    {
        IReadOnlyList<string> names;
        try
        {
            names = _driveNames();
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
        {
            Notice = $"Windows couldn't list the drives: {exception.Message}";
            return;
        }

        foreach (var name in names)
        {
            var label = $"Disk {name}";
            if (Drives.All(row => row.Label != label))
                Drives.Add(new WidgetRowViewModel(label, "Vitals.Purple.Brush", () => _sampleDrive(name)));
        }
    }

    [RelayCommand]
    private void BackToFull() => _backToFull();

    [RelayCommand]
    private void Close() => _close();
}
