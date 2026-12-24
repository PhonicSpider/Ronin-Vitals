using RoninVitals.Models;

namespace RoninVitals.Services;

// ProblemCode is Device Manager's code; 0 means working.
public sealed record BluetoothDevice(string Name, int ProblemCode);

public static class ConnectedDeviceRules
{
    private const int DisabledCode = 22;

    public static CheckResult JudgeBluetooth(IReadOnlyList<BluetoothDevice> radios)
    {
        if (radios.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Windows doesn't list a Bluetooth adapter. If this PC should have one, its driver may be missing or it's switched off in the BIOS.");

        var broken = radios.FirstOrDefault(radio => radio.ProblemCode != 0);
        if (broken is null) return new CheckResult(CheckStatus.Pass, $"The Bluetooth adapter ({radios[0].Name}) is working.");

        return broken.ProblemCode == DisabledCode
            ? new CheckResult(CheckStatus.Bad, $"The Bluetooth adapter ({broken.Name}) is turned off in Device Manager.")
            : new CheckResult(CheckStatus.Bad, $"The Bluetooth adapter ({broken.Name}) reports a problem (Device Manager code {broken.ProblemCode}).");
    }

    public static CheckResult JudgeUsbSleep(bool pluggedIn, bool onBattery) =>
        pluggedIn || onBattery
            ? new CheckResult(CheckStatus.Pass, "Windows may put idle USB devices to sleep, which is its normal setting. If a USB device disconnects by itself, try turning \"USB selective suspend\" off in your power plan.")
            : new CheckResult(CheckStatus.Pass, "Windows isn't putting USB devices to sleep to save power.");
}
