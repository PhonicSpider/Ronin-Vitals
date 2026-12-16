using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using RoninVitals.Models;

namespace RoninVitals.Analyzer.Tools;

/// <summary>
/// What every tool panel shares: the scan it works on, a tagged line in the activity log, and a way to do the slow part off the
/// window thread. A newer request cancels the one before it, and closing the tool cancels whatever is running.
/// </summary>
public abstract partial class AnalyzerPanelBase : ObservableObject
{
    private readonly string _logTag;
    private CancellationTokenSource? _currentWork;

    protected AnalyzerPanelBase(AnalyzerContext context, string logTag)
    {
        Context = context;
        _logTag = logTag;
    }

    protected AnalyzerContext Context { get; }

    /// <summary>The scan's top folder. A tool that needs a scan is only opened with one.</summary>
    protected DiskNode ScanRoot => Context.ScanRoot ?? throw new InvalidOperationException("This tool needs a finished scan.");

    /// <summary>Completes when the latest request has shown its result. Tests await it; the screen does not need to.</summary>
    public Task Loading { get; protected set; } = Task.CompletedTask;

    [ObservableProperty] private bool _isWorking;

    /// <summary>One line that says what the list shows, or why it is empty. Read out when it changes.</summary>
    [ObservableProperty] private string _summaryText = string.Empty;

    protected void LogLine(string text) => Context.Log.Write(ConsoleLineKind.Output, $"[{_logTag}] {text}");

    /// <summary>
    /// Runs <paramref name="work"/> off the window thread, then hands its result to <paramref name="show"/> unless a newer request replaced it.
    /// The work is given a token that is cancelled when a newer request arrives or the tool closes, and should check it as it goes.
    /// </summary>
    protected async Task ComputeAsync<TResult>(Func<CancellationToken, TResult> work, Action<TResult> show)
    {
        _currentWork?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Context.CancellationToken);
        _currentWork = cancellation;
        IsWorking = true;
        try
        {
            var result = await Task.Run(() => work(cancellation.Token), cancellation.Token);
            if (!cancellation.IsCancellationRequested) show(result);
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer request, or the tool was closed. Nothing to show.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LogLine($"Could not finish: {exception.Message}");
            SummaryText = "This could not finish. The activity log has the reason.";
        }
        finally
        {
            if (ReferenceEquals(_currentWork, cancellation))
            {
                IsWorking = false;
                _currentWork = null;
            }

            cancellation.Dispose();
        }
    }
}
