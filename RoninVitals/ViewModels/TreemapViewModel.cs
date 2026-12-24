using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Analyzer;

namespace RoninVitals.ViewModels;

/// <summary>One box of the treemap as the screen draws it.</summary>
public sealed record TreemapBox(DiskNode Node, double X, double Y, double Width, double Height, string SizeText, string ShareText, bool IsRest)
{
    public string Name => Node.Name;
    public bool IsDirectory => Node.IsDirectory;
    public bool CanOpen => !IsRest && Node.Children.Count > 0;

    /// <summary>Text is only drawn in a box with room for it. The name and size are always on the tooltip and read aloud.</summary>
    public bool ShowsText => Width >= 56 && Height >= 30;

    public string AutomationName => $"{Name}, {(IsRest ? "grouped" : IsDirectory ? "folder" : "file")}, {SizeText}, {ShareText} of this folder";
    public override string ToString() => AutomationName;
}

/// <summary>
/// The treemap of one folder of the scan: a box per item, biggest first, each sized by its share. The boxes are also a list in size
/// order, so a keyboard or screen reader can go through them without seeing the picture.
/// </summary>
public sealed partial class TreemapViewModel : ObservableObject
{
    private readonly Action<DiskNode?> _select;
    private DiskNode? _root;
    private double _width;
    private double _height;

    [ObservableProperty] private DiskNode? _folder;
    [ObservableProperty] private IReadOnlyList<TreemapBox> _boxes = [];
    [ObservableProperty] private TreemapBox? _selectedBox;

    public TreemapViewModel(Action<DiskNode?> select) => _select = select;

    public string FolderText => Folder is null ? string.Empty : $"{Folder.FullPath}  {SizeText.Describe(Folder.SizeBytes)}";

    /// <summary>Starts at the top of a scan. Showing the same scan again stays in the folder that was open.</summary>
    public void Show(DiskNode root)
    {
        if (_root == root && Folder is not null) return;

        _root = root;
        Folder = root;
    }

    public void Clear()
    {
        _root = null;
        Folder = null;
    }

    public void Resize(double width, double height)
    {
        _width = width;
        _height = height;
        Arrange();
    }

    partial void OnFolderChanged(DiskNode? value)
    {
        OnPropertyChanged(nameof(FolderText));
        UpCommand.NotifyCanExecuteChanged();
        Arrange();
    }

    partial void OnSelectedBoxChanged(TreemapBox? value)
    {
        if (value is { IsRest: false }) _select(value.Node);
    }

    [RelayCommand]
    private void Open(TreemapBox? box)
    {
        if (box is { CanOpen: true }) Folder = box.Node;
    }

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void Up() => Folder = Folder?.Parent;

    private bool CanGoUp() => Folder is not null && Folder != _root;

    private void Arrange()
    {
        SelectedBox = null;
        if (Folder is not { } folder)
        {
            Boxes = [];
            return;
        }

        var total = folder.Children.Sum(child => (double)child.SizeBytes);
        Boxes = TreemapLayout.Compute(folder, _width, _height)
            .Select(tile => new TreemapBox(tile.Node, tile.X, tile.Y, tile.Width, tile.Height, SizeText.Describe(tile.Node.SizeBytes),
                (total > 0 ? tile.Node.SizeBytes / total : 0).ToString("P0", System.Globalization.CultureInfo.InvariantCulture), tile.IsRest))
            .ToList();
    }
}
