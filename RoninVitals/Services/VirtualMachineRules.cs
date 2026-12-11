namespace RoninVitals.Services;

/// <summary>Tells a virtual machine from a physical PC by the maker and model its firmware reports, with no machine access so it can be tested.</summary>
public static class VirtualMachineRules
{
    private static readonly string[] MakerMarkers = ["VMware", "innotek", "QEMU", "Xen", "Parallels", "Red Hat", "Nutanix", "Amazon EC2", "Google"];
    private static readonly string[] ModelMarkers = ["Virtual Machine", "VMware", "VirtualBox", "KVM", "Standard PC (", "HVM domU", "Parallels", "Google Compute Engine", "BHYVE"];

    public static bool IsVirtualMachine(string? maker, string? model)
    {
        if (string.IsNullOrWhiteSpace(maker) && string.IsNullOrWhiteSpace(model)) return false;

        return ModelMarkers.Any(marker => model?.Contains(marker, StringComparison.OrdinalIgnoreCase) == true)
            || MakerMarkers.Any(marker => maker?.Contains(marker, StringComparison.OrdinalIgnoreCase) == true)
            || (maker?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) == true && model?.Contains("Virtual", StringComparison.OrdinalIgnoreCase) == true);
    }
}
