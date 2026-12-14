using RoninVitals.Analyzer;
using RoninVitals.Models;

namespace RoninVitals.Tests;

public class ActivityLogTests
{
    [Fact]
    public void OnlyTheLastTwoThousandLinesAreKept()
    {
        var log = new ActivityLog();

        for (var number = 1; number <= 2005; number++) log.Write(ConsoleLineKind.Output, $"line {number}");

        Assert.Equal(2000, log.Lines.Count);
        Assert.Equal("line 6", log.Lines[0].Text);
        Assert.Equal("line 2005", log.Lines[^1].Text);
    }

    [Fact]
    public void WritesFromSeveralThreadsAreAllKeptAndNeverThrow()
    {
        var log = new ActivityLog();

        Parallel.For(0, 4, _ =>
        {
            for (var number = 0; number < 400; number++) log.Write(ConsoleLineKind.Output, "from a worker");
        });

        Assert.Equal(1600, log.Lines.Count);
    }

    [Fact]
    public void ACommandStaysACommandAndOutputStaysOutput()
    {
        var log = new ActivityLog();

        log.Write(ConsoleLineKind.Command, "dism /online");
        log.Write(ConsoleLineKind.Output, "done");

        Assert.Equal([ConsoleLineKind.Command, ConsoleLineKind.Output], log.Lines.Select(line => line.Kind));
    }

    [Fact]
    public void ClearEmptiesTheLog()
    {
        var log = new ActivityLog();
        log.Write(ConsoleLineKind.Output, "something");

        log.Clear();

        Assert.Empty(log.Lines);
    }

    [Fact]
    public void AMarshallingFunctionDecidesWhereTheLinesAreAdded()
    {
        var queued = new List<Action>();
        var log = new ActivityLog(queued.Add);

        log.Write(ConsoleLineKind.Output, "later");

        Assert.Empty(log.Lines);
        queued.ForEach(action => action());
        Assert.Single(log.Lines);
    }
}
