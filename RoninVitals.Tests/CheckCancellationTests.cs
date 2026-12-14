using System.Diagnostics;
using RoninVitals.Models;
using RoninVitals.Services;
using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Leaving a card must stop the scan it started, and must not touch checks nobody called off.</summary>
public class CheckCancellationTests
{
    private static readonly TimeSpan HangLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PromptlyLimit = TimeSpan.FromSeconds(8);

    [Fact]
    public async Task AToolIsStoppedWhenItsCheckIsCalledOff()
    {
        using var callOff = new CancellationTokenSource();
        var watch = Stopwatch.StartNew();
        var running = CheckCancellation.RunAsync(() => ProcessRunner.Run("ping.exe", "-n 60 127.0.0.1", TimeSpan.FromMinutes(2)), callOff.Token);

        await Task.Delay(500);
        callOff.Cancel();
        var result = await running.WaitAsync(HangLimit);

        Assert.True(result.Cancelled);
        Assert.False(result.Succeeded);
        Assert.True(watch.Elapsed < PromptlyLimit, $"took {watch.Elapsed}");
    }

    [Fact]
    public void AToolRunsToTheEndWhenNothingCalledItOff()
    {
        var result = ProcessRunner.Run("cmd.exe", "/c echo done", TimeSpan.FromSeconds(15));

        Assert.True(result.Succeeded);
        Assert.False(result.Cancelled);
    }

    [Fact]
    public async Task ACheckSeesTheTokenOfTheCardThatStartedIt()
    {
        using var callOff = new CancellationTokenSource();
        callOff.Cancel();

        var seen = await CheckCancellation.RunAsync(() => CheckCancellation.Current.IsCancellationRequested, callOff.Token);

        Assert.True(seen);
    }

    [Fact]
    public async Task AnotherCheckStartedLaterIsNotAffected()
    {
        using var callOff = new CancellationTokenSource();
        callOff.Cancel();
        await CheckCancellation.RunAsync(() => 0, callOff.Token);

        var seen = await Task.Run(() => CheckCancellation.Current.IsCancellationRequested);

        Assert.False(seen);
    }

    [Fact]
    public async Task ResettingARunningCardCallsOffItsChecks()
    {
        var started = new ManualResetEventSlim();
        var sawCallOff = false;
        var symptom = new Symptom
        {
            Id = "slow",
            Title = "Slow",
            Subtitle = "Slow",
            Checks =
            [
                new CheckDefinition
                {
                    Label = "Waits for the call-off",
                    ScriptedStatus = CheckStatus.Pass,
                    ResultText = "ok",
                    RealCheck = () =>
                    {
                        started.Set();
                        sawCallOff = CheckCancellation.Current.WaitHandle.WaitOne(HangLimit);
                        return new CheckResult(CheckStatus.Pass, "ok");
                    },
                },
            ],
        };
        var card = new SymptomCardViewModel(symptom, _ => { }, () => { });

        var run = card.RunDiagnosticCommand.ExecuteAsync(null);
        Assert.True(started.Wait(HangLimit));
        card.ResetRun();
        await run.WaitAsync(HangLimit);

        Assert.True(sawCallOff);
    }

    [Fact]
    public async Task TheRunButtonStaysUsableWhileChecksRunSoKeyboardFocusIsKept()
    {
        var started = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var symptom = new Symptom
        {
            Id = "held",
            Title = "Held",
            Subtitle = "Held",
            Checks =
            [
                new CheckDefinition
                {
                    Label = "Waits to be released",
                    ScriptedStatus = CheckStatus.Pass,
                    ResultText = "ok",
                    RealCheck = () =>
                    {
                        started.Set();
                        release.Wait(HangLimit);
                        return new CheckResult(CheckStatus.Pass, "ok");
                    },
                },
            ],
        };
        var card = new SymptomCardViewModel(symptom, _ => { }, () => { });

        var run = card.RunDiagnosticCommand.ExecuteAsync(null);
        Assert.True(started.Wait(HangLimit));

        Assert.True(card.RunDiagnosticCommand.CanExecute(null));
        Assert.Equal("Checking…", card.RunButtonLabel);

        release.Set();
        await run.WaitAsync(HangLimit);
    }

    [Fact]
    public async Task AToolIsNotEvenStartedForACheckThatWasAlreadyCalledOff()
    {
        using var callOff = new CancellationTokenSource();
        callOff.Cancel();

        var result = await CheckCancellation.RunAsync(() => ProcessRunner.Run("cmd.exe", "/c echo should-not-run", TimeSpan.FromSeconds(15)), callOff.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public async Task ALateResultFromAnAbandonedRunDoesNotOverwriteTheNextRun()
    {
        var release = new ManualResetEventSlim();
        var firstCallStarted = new ManualResetEventSlim();
        var calls = 0;
        var symptom = new Symptom
        {
            Id = "stale",
            Title = "Stale",
            Subtitle = "Stale",
            Checks =
            [
                new CheckDefinition
                {
                    Label = "Ignores the call-off",
                    ScriptedStatus = CheckStatus.Pass,
                    ResultText = "ok",
                    RealCheck = () =>
                    {
                        if (Interlocked.Increment(ref calls) > 1) return new CheckResult(CheckStatus.Pass, "second run");

                        firstCallStarted.Set();
                        release.Wait(HangLimit); // does not look at the token, like a slow network check
                        return new CheckResult(CheckStatus.Bad, "first run, too late");
                    },
                },
            ],
        };
        var card = new SymptomCardViewModel(symptom, _ => { }, () => { });

        var firstRun = card.RunDiagnosticCommand.ExecuteAsync(null);
        Assert.True(firstCallStarted.Wait(HangLimit));
        card.ResetRun();
        await card.RunDiagnosticCommand.ExecuteAsync(null).WaitAsync(HangLimit);
        release.Set();
        await firstRun.WaitAsync(HangLimit);

        var row = Assert.Single(card.Checks);
        Assert.Equal(CheckStatus.Pass, row.Status);
        Assert.Equal("second run", row.ResultText);
    }
}
