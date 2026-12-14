using System.Collections.ObjectModel;

namespace RoninVitals.ViewModels;

public sealed class VendorGroupViewModel
{
    public required string VendorName { get; init; }
    public required ObservableCollection<DriverRowViewModel> Rows { get; init; }

    /// <summary>A list item with no name of its own is announced as its class name, so the name comes from here.</summary>
    public override string ToString() => VendorName;
}
