using System.IO;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public sealed class ActionLogLockedTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ronin-log-{Guid.NewGuid():N}.jsonl");

    [Fact]
    public void ALongLogThatCannotBeTrimmedIsStillShown()
    {
        File.WriteAllLines(_path, Enumerable.Range(1, 3).Select(number => $$"""{"Timestamp":"2026-01-0{{number}}T00:00:00+00:00","Description":"Change {{number}}","Note":""}"""));
        File.SetAttributes(_path, FileAttributes.ReadOnly);

        var entries = new ActionLogStore(_path, maxEntriesKept: 2).LoadRecent();

        Assert.Equal(["Change 2", "Change 3"], entries.Select(entry => entry.Description));
    }

    public void Dispose()
    {
        foreach (var file in new[] { _path, _path + ".tmp" }.Where(File.Exists))
        {
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
        }
    }
}
