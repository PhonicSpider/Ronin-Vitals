using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RoninVitals.Services;

namespace RoninVitals.Analyzer.Tools;

/// <summary>A kind of file the scan can be saved as. <see cref="FileFilter"/> is in the form the save dialog takes, such as "Text report|*.txt".</summary>
public sealed record ExportFormat(string Label, string Description, string Extension, string FileFilter, string SuggestedName)
{
    public override string ToString() => Label;
}

/// <summary>Saves the scan as a text report or a file list. The only thing it writes is the one new file the person picks.</summary>
public sealed partial class ExportPanel : AnalyzerPanelBase
{
    private const int FileListCount = 1_000;
    private readonly Func<string, ExportFormat, string?> _choosePath;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<string, long?>? _restorePointBytes;
    private bool _isSaving;

    [ObservableProperty] private ExportFormat _selectedFormat;

    /// <summary>What happened the last time Save was pressed. Read out when it changes.</summary>
    [ObservableProperty] private string _resultMessage = string.Empty;

    /// <param name="choosePath">Asks the person where to save, given a suggested file name and the format. Returns null when they cancel.</param>
    public ExportPanel(AnalyzerContext context, Func<string, ExportFormat, string?> choosePath, Func<DateTimeOffset>? now = null, Func<string, long?>? restorePointBytes = null) : base(context, "Export")
    {
        _restorePointBytes = restorePointBytes;
        _choosePath = choosePath;
        _now = now ?? (() => DateTimeOffset.Now);
        FormatChoices =
        [
            new("Report (text)", "A readable summary: the biggest folders and files, the file types, and where Windows keeps space.", ".txt", "Text report (*.txt)|*.txt", "Disk report"),
            new("File list (spreadsheet)", $"The {FileListCount:N0} biggest files with their sizes and dates, as a CSV file that opens in a spreadsheet.", ".csv", "Spreadsheet file (*.csv)|*.csv", "Largest files"),
            new("Report (web page)", "The same summary as a page that opens in any web browser.", ".html", "Web page (*.html)|*.html", "Disk report"),
        ];
        _selectedFormat = FormatChoices[0];
    }

    public IReadOnlyList<ExportFormat> FormatChoices { get; }

    // Ctrl+click on the picked chip can clear it. A format is always needed, so the last one is kept.
    partial void OnSelectedFormatChanged(ExportFormat? oldValue, ExportFormat newValue)
    {
        if (newValue is null) SelectedFormat = oldValue!;
    }

    /// <summary>The standard Windows save dialog. It asks before replacing a file that already exists, so nothing is overwritten by surprise.</summary>
    public static string? ShowSaveDialog(string suggestedName, ExportFormat format)
    {
        var dialog = new SaveFileDialog
        {
            FileName = suggestedName,
            DefaultExt = format.Extension,
            Filter = format.FileFilter,
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = UserLocations.SaveDocumentsFolder(),
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    /// <summary>Stays enabled while it works, so keyboard focus is not thrown out of the button. A second press does nothing.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Save()
    {
        if (_isSaving) return;

        _isSaving = true;
        try
        {
            var format = SelectedFormat;
            var made = _now();
            var chosen = _choosePath($"{format.SuggestedName} {made:yyyy-MM-dd}{format.Extension}", format);
            ResultMessage = string.Empty;
            if (chosen is null)
            {
                ResultMessage = "Nothing was saved.";
                return;
            }

            await WriteAsync(chosen, format, made);
        }
        finally
        {
            _isSaving = false;
        }
    }

    private async Task WriteAsync(string path, ExportFormat format, DateTimeOffset made)
    {
        try
        {
            var root = ScanRoot;
            var content = await Task.Run(() => format.Extension switch
            {
                ".csv" => ScanReport.BuildFileListCsv(root, FileListCount),
                ".html" => ScanReportHtml.Build(root, made, _restorePointBytes),
                _ => ScanReport.BuildText(root, made, restorePointBytes: _restorePointBytes),
            }, Context.CancellationToken);
            // A byte order mark lets a spreadsheet read file names with accents correctly.
            await File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), Context.CancellationToken);
            ResultMessage = $"Saved to {path}";
            LogLine($"Saved the {format.Label.ToLowerInvariant()} to {path}");
        }
        catch (OperationCanceledException)
        {
            // The tool was closed while saving. Whatever was written is a new file the person chose, so nothing else is touched.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ResultMessage = "Could not save the file. Pick another place and try again.";
            LogLine($"Could not save to {path}: {exception.Message}");
        }
    }
}
