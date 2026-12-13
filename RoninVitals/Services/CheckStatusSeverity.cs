using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// How serious a status is, for picking the worst of several results. The enum's own order is not that order:
/// <see cref="CheckStatus.NotChecked"/> is declared last, so sorting by it would hide a real problem behind a check that could not run.
/// </summary>
public static class CheckStatusSeverity
{
    public static int Of(CheckStatus status) => status switch
    {
        CheckStatus.Bad => 4,
        CheckStatus.Warn => 3,
        CheckStatus.NotChecked => 2,
        CheckStatus.Pass => 1,
        _ => 0,
    };
}
