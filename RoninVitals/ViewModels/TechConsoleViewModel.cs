using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

/// <summary>
/// Backs the Tech Mode console panel for one expanded symptom card. Two kinds of lines end up
/// here: system lines appended as each diagnostic check completes (display only - no shell
/// round-trip, since most checks are in-process .NET/WMI calls with no literal command to run),
/// and technician-typed commands, which really do run through a live PowerShellConsoleService.
/// The shell process itself is created lazily on first real command, not on card expand - most
/// Tech Mode sessions will never type anything, and spawning powershell.exe isn't free.
/// </summary>
public partial class TechConsoleViewModel : ObservableObject, IDisposable
{
    private PowerShellConsoleService? _shell;
    private readonly Action<ActionLogEntry> _record;

    public TechConsoleViewModel(Action<ActionLogEntry>? record = null)
    {
        _record = record ?? ActionLogService.Record;
    }

    public ObservableCollection<ConsoleLine> Lines { get; } = new();

    [ObservableProperty] private string _inputText = string.Empty;
    [ObservableProperty] private bool _isBusy;

    /// <summary>Set when the technician pressed Stop, so the command's end is reported as a stop and not as an empty result or an error.</summary>
    private bool _stopRequested;

    public const string StoppedMessage = "Stopped. The shell was reset, so variables from earlier commands are gone.";

    public void AppendSystemLine(string label, string resultText)
    {
        Lines.Add(new ConsoleLine(ConsoleLineKind.Command, "> " + label));
        Lines.Add(new ConsoleLine(ConsoleLineKind.Output, resultText));
    }

    public void Clear() => Lines.Clear();

    [RelayCommand]
    private async Task RunInputAsync()
    {
        var command = InputText.Trim();
        if (command.Length == 0 || IsBusy) return;

        InputText = string.Empty;
        _stopRequested = false;
        IsBusy = true;
        Lines.Add(new ConsoleLine(ConsoleLineKind.Command, "> " + command));

        try
        {
            if (_shell is { HasEnded: true }) ResetShell(); // the technician typed exit, or the shell died
            _shell ??= await PowerShellConsoleService.CreateAsync();
            var output = await _shell.RunCommandAsync(command);
            if (_stopRequested) ReportStopped(command);
            else ReportOutput(command, output);
        }
        catch (Exception) when (_stopRequested)
        {
            // The shell was killed under the command, so a broken pipe is the expected end, not an error.
            ReportStopped(command);
        }
        catch (Exception exception)
        {
            Lines.Add(new ConsoleLine(ConsoleLineKind.Output, $"Error: {exception.Message}"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Ends a command that is still running, such as ping -t or a prompt waiting for input.</summary>
    [RelayCommand]
    private void Stop()
    {
        if (!IsBusy) return;

        _stopRequested = true;
        _shell?.Stop();
    }

    private void ReportOutput(string command, string output)
    {
        Lines.Add(new ConsoleLine(ConsoleLineKind.Output, output.Length == 0 ? "(no output)" : output));
        RecordInActionLog(command, Summarize(output));
    }

    private void ResetShell()
    {
        _shell?.Dispose();
        _shell = null; // the next command starts a fresh shell
    }

    private void ReportStopped(string command)
    {
        ResetShell();
        Lines.Add(new ConsoleLine(ConsoleLineKind.Output, StoppedMessage));
        RecordInActionLog(command, "stopped by the technician");
    }

    private void RecordInActionLog(string command, string result) =>
        _record(new ActionLogEntry
        {
            Description = $"Tech command: {command}",
            Timestamp = DateTime.Now,
            Note = $"Result: {result}",
        });

    /// <summary>Collapses possibly-multiline command output to one short line for the action
    /// log, which only has room for a single secondary line of text.</summary>
    private static string Summarize(string output)
    {
        const int maxLength = 200;
        var oneLine = output.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (oneLine.Length == 0) return "(no output)";
        return oneLine.Length > maxLength ? oneLine[..maxLength] + "…" : oneLine;
    }

    public void Dispose()
    {
        _stopRequested = true; // a command still running when the card closes is not reported as a result
        _shell?.Dispose();
    }
}
