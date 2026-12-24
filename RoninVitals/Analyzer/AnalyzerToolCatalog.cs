using RoninVitals.Analyzer.Tools;
using RoninVitals.Services;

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
        new("most-files", "Most files", "Lists the folders holding the most files, which are slow to copy and back up.",
            AnalyzerIcons.MostFiles, NeedsScan: true, context => new MostFilesPanel(context)),
        new("old-and-unused", "Old and unused", "Finds big files that have not been changed for a long time.",
            AnalyzerIcons.OldAndUnused, NeedsScan: true, context => new OldAndUnusedPanel(context)),
        new("file-types", "File types", "Shows how much space each kind of file takes, such as videos or disk images.",
            AnalyzerIcons.FileTypes, NeedsScan: true, context => new FileTypesPanel(context)),
        new("clean-up", "Clean-up", "Where space can often be freed: what Windows keeps, old installers and archives in Downloads, and big stores that are easy to forget.",
            AnalyzerIcons.WindowsSpace, NeedsScan: true, context => new CleanUpPanel(context, ShadowStorage.UsedBytes)),
        new("programs", "Programs", "Lists installed programs by size.",
            AnalyzerIcons.Programs, NeedsScan: false, context => new ProgramsPanel(context, InstalledPrograms.Read)),
        new("coverage", "Coverage", "Shows what the scan could not read or did not follow, so you know how complete it is.",
            AnalyzerIcons.Coverage, NeedsScan: true, context => new ScanCoveragePanel(context)),
        new("duplicates", "Duplicates", "Finds files with exactly the same contents. It reads the files, so it can take a while on a big scan.",
            AnalyzerIcons.Duplicate, NeedsScan: true, context => new DuplicatesPanel(context)),
        new("export", "Export", "Saves the scan as a text report or a spreadsheet file you can hand to someone.",
            AnalyzerIcons.Export, NeedsScan: true, context => new ExportPanel(context, ExportPanel.ShowSaveDialog, restorePointBytes: ShadowStorage.UsedBytes)),
    ];
}
