using RoninVitals.Models;

namespace RoninVitals.Services;

public sealed record AudioOutput(string Name, bool IsMuted, int VolumePercent);

public static class AudioRules
{
    private const int QuietPercent = 15;

    public static CheckResult JudgeOutput(AudioOutput? output)
    {
        if (output is null)
            return new CheckResult(CheckStatus.Bad, "Windows has no sound output device. Check the speakers or headphones are plugged in and switched on.");
        if (output.IsMuted)
            return new CheckResult(CheckStatus.Bad, $"Sound is muted. Windows is sending audio to {output.Name}.");
        if (output.VolumePercent <= 0)
            return new CheckResult(CheckStatus.Bad, $"The volume is at zero on {output.Name}.");
        if (output.VolumePercent < QuietPercent)
            return new CheckResult(CheckStatus.Warn, $"The volume is very low ({output.VolumePercent}%) on {output.Name}.");

        return new CheckResult(CheckStatus.Pass, $"Windows is sending sound to {output.Name} at {output.VolumePercent}%. If you expect it somewhere else, change the output device from the speaker icon on the taskbar.");
    }
}
