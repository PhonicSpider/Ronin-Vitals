using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

/// <summary>
/// A finished report shown inside the app. Nothing is written until the user chooses "Save this Report", so a report
/// they don't want never reaches the disk. The window shows <see cref="Html"/>, the same page a saved file contains.
/// </summary>
public sealed partial class ReportPreviewViewModel : ObservableObject
{
    private readonly DateTimeOffset _createdAt;

    public ReportPreviewViewModel(string title, string html, DateTimeOffset createdAt)
    {
        Title = title;
        Html = html;
        _createdAt = createdAt;
    }

    /// <summary>Takes a suggested file name and a starting folder; returns the picked path, or null if cancelled. Tests replace it.</summary>
    internal Func<string, string, string?> ChoosePath { get; set; } = ShowSaveDialog;

    public string Title { get; }
    public string Html { get; }

    /// <summary>Raised when the user chooses "Go back"; whatever hosts the window removes it.</summary>
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveButtonLabel))]
    private bool _isSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;
    public string SaveButtonLabel => IsSaving ? "Saving…" : "Save this Report";

    /// <summary>Stays enabled while it works and afterwards: focus stays put, and another copy can go elsewhere.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        IsSaving = true;
        try
        {
            StatusMessage = string.Empty; // so a repeat of the same message is announced again
            var path = ChoosePath(ReportService.FileName(Title, _createdAt), ReportService.SaveStartFolder);
            if (path is null)
            {
                StatusMessage = "Nothing was saved.";
                return;
            }

            await Task.Run(() => ReportService.SaveTo(Html, path));
            StatusMessage = $"Saved to {path}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Couldn't save the report: {exception.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    private static string? ShowSaveDialog(string suggestedName, string startFolder)
    {
        var dialog = new SaveFileDialog
        {
            FileName = suggestedName,
            DefaultExt = ".html",
            Filter = "Web page (*.html)|*.html",
            AddExtension = true,
            OverwritePrompt = true,
        };

        // The dialog ignores a folder that doesn't exist, so make it; if it can't be made, the dialog picks its own.
        try
        {
            Directory.CreateDirectory(startFolder);
            dialog.InitialDirectory = startFolder;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
