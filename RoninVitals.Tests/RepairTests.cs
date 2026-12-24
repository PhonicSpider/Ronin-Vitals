using System.IO;
using System.Net;
using System.Net.Http;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Repairing a damaged copy with the setup of its own version.</summary>
public class RepairTests
{
    private sealed class Machine : IFinishMachine
    {
        public int ExitCode { get; init; }
        public bool Passes { get; init; } = true;
        public FinishPlan? Ran { get; private set; }
        public List<string> Started { get; } = [];
        public List<string> Messages { get; } = [];

        public void WaitForExit(int processId) { }
        public (int ExitCode, string? InstalledRoot) RunSetup(FinishPlan plan) { Ran = plan; return (ExitCode, null); }
        public bool Verifies(string root) => Passes;
        public void ReplaceWithShortcut(string oldProgram, string newProgram) { }
        public void MoveDriveRootCopy(string oldRoot, string newRoot) { }
        public void Start(string program, params string[] arguments) => Started.Add(program);
        public void Tell(string message) => Messages.Add(message);
    }

    private static readonly RepairPlan Plan = new(@"C:\Apps\Ronin Vitals", 7);

    private static Task<bool> Run(Machine machine, Func<Task<string>>? download = null) =>
        Repair.RunAsync(Plan, portable: false, download ?? (() => Task.FromResult(@"C:\Temp\setup.exe")), machine, @"C:\Logs\update.log");

    [Fact]
    public async Task ARepairInstallsOverTheSameFolder_ChecksIt_AndStartsIt()
    {
        var machine = new Machine();

        Assert.True(await Run(machine));
        Assert.Contains(@"/DIR=C:\Apps\Ronin Vitals", machine.Ran!.SetupArguments);
        Assert.Equal([@"C:\Apps\Ronin Vitals\RoninVitals.exe"], machine.Started);
    }

    [Fact]
    public async Task WithNoInternet_ItWarns_AndStartsNothing()
    {
        var machine = new Machine();

        Assert.False(await Run(machine, () => throw new HttpRequestException("No such host is known.")));
        Assert.Contains("needs the internet", Assert.Single(machine.Messages));
        Assert.Contains(Repair.CannotStart, machine.Messages[0]);
        Assert.Empty(machine.Started);
        Assert.Null(machine.Ran);
    }

    [Fact]
    public async Task AReleaseWithNoInstaller_IsNotCalledAnInternetProblem()
    {
        var machine = new Machine();

        await Run(machine, () => throw new UpdateException("Version 0.5.0 has no installer to repair from."));

        Assert.Contains("no installer to repair from", Assert.Single(machine.Messages));
        Assert.DoesNotContain("internet", machine.Messages[0]);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(0, false)]
    public async Task ARepairThatDidNotWork_StartsNothing(int exitCode, bool passes)
    {
        var machine = new Machine { ExitCode = exitCode, Passes = passes };

        Assert.False(await Run(machine));
        Assert.Empty(machine.Started);
    }

    private sealed class Answers(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request.RequestUri!.ToString()));
    }

    [Fact]
    public async Task TheSetupForTheSameVersionIsFoundByItsTag()
    {
        const string name = "RoninVitals-0.5.0-win-x64-setup.exe";
        const string download = "https://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.5.0/";
        var release = $$"""
            {"tag_name":"v0.5.0","assets":[
              {"name":"{{name}}","browser_download_url":"{{download}}{{name}}","size":100},
              {"name":"{{name}}.sha256","browser_download_url":"{{download}}{{name}}.sha256","size":100}]}
            """;
        using var http = new HttpClient(new Answers(url => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(url.EndsWith(".sha256") ? $"{new string('a', 64)}  {name}" : release),
        }));

        var found = await new AppUpdateService(http, new Version(0, 5, 0), "win-x64").FindRepairAsync(new Version(0, 5, 0), CancellationToken.None);

        Assert.True(found is { IsSetup: true });
        Assert.Equal(download + name, found.PackageUrl);
    }
}
