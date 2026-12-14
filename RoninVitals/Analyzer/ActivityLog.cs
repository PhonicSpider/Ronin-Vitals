using System.Collections.ObjectModel;
using RoninVitals.Models;

namespace RoninVitals.Analyzer;

/// <summary>What the Analyzer is doing, line by line, for the read-only panel. Keeps only the newest lines so a long scan can't grow it without limit.</summary>
public sealed class ActivityLog : IAnalyzerLog
{
    public const int MaxLines = 2000;

    private readonly object _gate = new();
    private readonly Action<Action> _runWhereLinesAreShown;

    /// <param name="runWhereLinesAreShown">Runs a change on the thread that owns <see cref="Lines"/>. By default it runs right away.</param>
    public ActivityLog(Action<Action>? runWhereLinesAreShown = null) => _runWhereLinesAreShown = runWhereLinesAreShown ?? (change => change());

    public ObservableCollection<ConsoleLine> Lines { get; } = [];

    /// <summary>Safe to call from any thread.</summary>
    public void Write(ConsoleLineKind kind, string text) => _runWhereLinesAreShown(() =>
    {
        lock (_gate)
        {
            Lines.Add(new ConsoleLine(kind, text));
            while (Lines.Count > MaxLines) Lines.RemoveAt(0);
        }
    });

    public void Clear() => _runWhereLinesAreShown(() =>
    {
        lock (_gate) Lines.Clear();
    });
}

/// <summary>Where the Analyzer and its tools write what they do.</summary>
public interface IAnalyzerLog
{
    void Write(ConsoleLineKind kind, string text);
}
