using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class VirtualMachineRulesTests
{
    [Theory]
    [InlineData("Microsoft Corporation", "Virtual Machine", true)]
    [InlineData("VMware, Inc.", "VMware7,1", true)]
    [InlineData("VMware, Inc.", "VMware Virtual Platform", true)]
    [InlineData("innotek GmbH", "VirtualBox", true)]
    [InlineData("QEMU", "Standard PC (Q35 + ICH9, 2009)", true)]
    [InlineData("Xen", "HVM domU", true)]
    [InlineData("Amazon EC2", "t3.large", true)]
    [InlineData("Dell Inc.", "Latitude 5540", false)]
    [InlineData("LENOVO", "20XW0055US", false)]
    [InlineData("Microsoft Corporation", "Surface Laptop 5", false)]
    [InlineData("Micro-Star International Co., Ltd.", "MS-7C91", false)]
    [InlineData("", "", false)]
    [InlineData(null, null, false)]
    public void IsVirtualMachine_ReadsTheMakerAndModelTheFirmwareReports(string? maker, string? model, bool expected) =>
        Assert.Equal(expected, VirtualMachineRules.IsVirtualMachine(maker, model));
}
