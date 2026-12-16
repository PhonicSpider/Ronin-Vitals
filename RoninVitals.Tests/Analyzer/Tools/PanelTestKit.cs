using RoninVitals.Analyzer;
using RoninVitals.Models;

namespace RoninVitals.Tests;

/// <summary>A log that keeps what it is given, and a quick way to make the context a tool panel receives.</summary>
internal sealed class RecordingLog : IAnalyzerLog
{
    public List<string> Lines { get; } = [];

    public void Write(ConsoleLineKind kind, string text) => Lines.Add(text);
}

internal static class PanelTestKit
{
    public static AnalyzerContext Context(DiskNode? scanRoot, RecordingLog? log = null, Action<DiskNode?>? select = null, CancellationToken cancellationToken = default) =>
        new(scanRoot, select ?? (_ => { }), log ?? new RecordingLog(), cancellationToken);
}
