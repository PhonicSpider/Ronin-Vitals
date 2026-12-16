using RoninVitals.Analyzer.Tools;

namespace RoninVitals.Analyzer;

/// <summary>
/// Every tool the Analyzer offers, in the order its tabs appear. Add a tool by adding it here and a DataTemplate for its panel in
/// AnalyzerToolTemplates.xaml. The icons come from AnalyzerIcons; the ones without a final drawing yet are placeholders.
/// </summary>
public static class AnalyzerToolCatalog
{
    public static IReadOnlyList<AnalyzerTool> All { get; } =
    [
        new("largest-files", "Largest files", "Lists the biggest files in the scan, so you can see what is using the space.",
            AnalyzerIcons.LargestFiles, NeedsScan: true, context => new LargestFilesPanel(context)),
        new("old-and-unused", "Old and unused", "Finds big files that have not been changed for a long time.",
            AnalyzerIcons.OldAndUnused, NeedsScan: true, context => new OldAndUnusedPanel(context)),
        new("file-types", "File types", "Shows how much space each kind of file takes, such as videos or disk images.",
            AnalyzerIcons.FileTypes, NeedsScan: true, context => new FileTypesPanel(context)),
        new("windows-space", "Windows space", "Shows what the hibernation file, update downloads, old Windows copy, temp files and other Windows space hogs take, and what each one is.",
            AnalyzerIcons.WindowsSpace, NeedsScan: true, context => new WindowsSpacePanel(context)),
        new("duplicates", "Duplicates", "Finds files with exactly the same contents. It reads the files, so it can take a while on a big scan.",
            AnalyzerIcons.Duplicate, NeedsScan: true, context => new DuplicatesPanel(context)),
        new("export", "Export", "Saves the scan as a text report or a spreadsheet file you can hand to someone.",
            AnalyzerIcons.Export, NeedsScan: true, context => new ExportPanel(context, ExportPanel.ShowSaveDialog)),
    ];
}
