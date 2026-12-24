using System.ServiceProcess;
using RoninVitals.Models;

namespace RoninVitals.Services;

// Status is null when the service isn't installed.
public sealed record ServiceReading(string Name, string FriendlyName, ServiceControllerStatus? Status, ServiceStartMode StartMode, bool MustBeRunning);

public static class ServiceHealthRules
{
    public static CheckResult Judge(string area, IReadOnlyList<ServiceReading> services)
    {
        var installed = services.Where(service => service.Status is not null).ToList();
        if (installed.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, $"Couldn't find the Windows services that {area} relies on.");

        var switchedOff = installed.Where(service => service.StartMode == ServiceStartMode.Disabled).Select(service => service.FriendlyName).ToList();
        if (switchedOff.Count > 0)
            return new CheckResult(CheckStatus.Bad, $"{CheckText.Examples(switchedOff)} {CheckText.Plural(switchedOff.Count, "is", "are")} switched off, so {area} can't work properly.");

        var stopped = installed.Where(service => service.MustBeRunning && service.Status != ServiceControllerStatus.Running).Select(service => service.FriendlyName).ToList();
        if (stopped.Count > 0)
            return new CheckResult(CheckStatus.Bad, $"{CheckText.Examples(stopped)} {CheckText.Plural(stopped.Count, "isn't", "aren't")} running. {Capitalize(area)} needs {CheckText.Plural(stopped.Count, "it", "them")}.");

        return new CheckResult(CheckStatus.Pass, $"The Windows services needed for {area} are in order.");
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<ServiceReading> services) =>
    [
        new ReportTable("Windows services", ["Service", "State", "Start"],
            services.Select(service => new ReportRow(
                [service.FriendlyName, service.Status?.ToString() ?? "Not installed", service.Status is null ? "-" : service.StartMode.ToString()],
                service.StartMode == ServiceStartMode.Disabled ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal)).ToList()),
    ];
}
