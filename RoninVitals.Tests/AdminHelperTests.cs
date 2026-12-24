using System.IO;
using System.IO.Pipes;
using RoninVitals.Models;
using RoninVitals.Services.Admin;
using Xunit;

namespace RoninVitals.Tests;

public class AdminHelperTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private static AdminJobs Jobs(Func<CheckResult>? check = null) => new(new Dictionary<string, AdminJobs.Job>
    {
        ["look"] = new(_ => new AdminReply(Check: (check ?? (() => new CheckResult(CheckStatus.Pass, "fine")))())),
    });

    /// <summary>Runs the real server in this process in place of an elevated one.</summary>
    internal sealed class InProcessHelper(AdminJobs jobs, Func<int, bool>? isExpectedClient = null) : IAdminHelperStarter
    {
        private CancellationTokenSource _stop = new();
        public int Starts { get; private set; }
        public bool Declines { get; set; }
        public Task Server { get; private set; } = Task.CompletedTask;

        public void Lock() => _stop.Cancel();

        public AdminHelperStart Start(string pipeName)
        {
            if (Declines) return new AdminHelperStart(null, Declined: true);

            Starts++;
            _stop = new CancellationTokenSource();
            var server = AdminHelperServer.Create(pipeName);
            Server = AdminHelperServer.ServeAsync(server, jobs, isExpectedClient ?? (id => id == Environment.ProcessId), _stop.Token);
            var running = Server;
            return new AdminHelperStart(new AdminHelper(Environment.ProcessId, () => running.IsCompleted));
        }
    }

    [Fact]
    public void AJobRunsInTheHelper_AndOneApprovalServesTheNextOne()
    {
        var helper = new InProcessHelper(Jobs());
        using var session = new AdminSession(helper);

        Assert.Equal("fine", session.Run("look").Check!.ResultText);
        Assert.Equal("fine", session.Run("look").Check!.ResultText);
        Assert.Equal(1, helper.Starts);
        Assert.True(session.IsOn);
    }

    [Fact]
    public async Task AfterTheScreenLocks_TheNextJobAsksAgain()
    {
        var helper = new InProcessHelper(Jobs());
        using var session = new AdminSession(helper);
        session.Run("look");

        helper.Lock();
        await helper.Server.WaitAsync(Soon);

        Assert.NotNull(session.Run("look").Check);
        Assert.Equal(2, helper.Starts);
    }

    [Fact]
    public async Task TurningAdminOff_EndsTheHelper()
    {
        var helper = new InProcessHelper(Jobs());
        using var session = new AdminSession(helper);
        session.Run("look");

        session.TurnOff();
        await helper.Server.WaitAsync(Soon);

        Assert.False(session.IsOn);
        session.Run("look");
        Assert.Equal(2, helper.Starts);
    }

    [Fact]
    public async Task ALockDuringAJob_LetsItFinish()
    {
        InProcessHelper? helper = null;
        helper = new InProcessHelper(Jobs(() =>
        {
            helper!.Lock();
            return new CheckResult(CheckStatus.Warn, "finished anyway");
        }));
        using var session = new AdminSession(helper);

        Assert.Equal("finished anyway", session.Run("look").Check!.ResultText);
        await helper.Server.WaitAsync(Soon);
    }

    [Fact]
    public void ADeclinedPrompt_IsSaidSo_AndNothingIsLeftOn()
    {
        using var session = new AdminSession(new InProcessHelper(Jobs()) { Declines = true });

        var reply = session.Run("look");

        Assert.Equal(AdminReply.Declined, reply.Error);
        Assert.False(session.IsOn);
    }

    [Fact]
    public void DecliningOnce_CoversTheRestOfThatPress_ButNotTheNext()
    {
        var helper = new InProcessHelper(Jobs()) { Declines = true };
        using var session = new AdminSession(helper);

        using (session.OneRequest())
        {
            session.Run("look");
            helper.Declines = false;
            Assert.Equal(AdminReply.Declined, session.Run("look").Error);
        }

        Assert.NotNull(session.Run("look").Check);
    }

    [Theory]
    [InlineData("format-drive", null)]
    [InlineData("look", "an argument it does not take")]
    public void AJobThatIsNotOnTheList_OrHasAStrayArgument_IsRefused(string job, string? argument)
    {
        using var session = new AdminSession(new InProcessHelper(AdminJobs.Checked(new Dictionary<string, AdminJobs.Job> { ["look"] = new(_ => new AdminReply()) })));

        var reply = session.Run(job, argument);

        Assert.Null(reply.Check);
        Assert.NotNull(reply.Error);
    }

    [Fact]
    public void AClientTheHelperWasNotStartedFor_GetsNothing()
    {
        var ran = false;
        var jobs = Jobs(() => { ran = true; return new CheckResult(CheckStatus.Pass, "x"); });
        using var session = new AdminSession(new InProcessHelper(jobs, isExpectedClient: _ => false));

        Assert.NotNull(session.Run("look").Error);
        Assert.False(ran);
    }

    [Fact]
    public async Task AnOversizedRequest_EndsTheSessionWithoutReadingIt()
    {
        var name = "vitals-test-" + Guid.NewGuid().ToString("N");
        var server = AdminHelperServer.Create(name);
        var serving = AdminHelperServer.ServeAsync(server, Jobs(), _ => true, CancellationToken.None);
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut);
        await client.ConnectAsync(5000);

        client.Write(BitConverter.GetBytes(int.MaxValue));

        await serving.WaitAsync(Soon);
    }

    /// <summary>The app is often a different account from the helper, so it gets in on the rule for people signed in here.</summary>
    [Fact]
    public async Task SomeoneSignedInHere_CanOpenThePipeWithoutBeingTheHelpersAccount()
    {
        var name = "vitals-test-" + Guid.NewGuid().ToString("N");
        using var server = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0,
            AdminHelperServer.AccessFor(owner: null));
        var waiting = server.WaitForConnectionAsync();
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut);

        client.Connect(5000);

        await waiting.WaitAsync(Soon);
    }

    [Fact]
    public void AReplyKeepsItsTables()
    {
        var table = new ReportTable("Drives", ["Drive", "State"], [new ReportRow(["C:", "ok"], ReportRowEmphasis.Notable)], "note", true);
        using var stream = new MemoryStream();

        AdminProtocol.Write(stream, new AdminReply(new CheckResult(CheckStatus.Bad, "text", "cmd", "detail", [table])), AdminProtocol.MaxReplyBytes);
        stream.Position = 0;
        var read = AdminProtocol.Read<AdminReply>(stream, AdminProtocol.MaxReplyBytes)!.Check!;

        Assert.Equal(CheckStatus.Bad, read.Status);
        var row = Assert.Single(Assert.Single(read.Tables!).Rows);
        Assert.Equal(["C:", "ok"], row.Cells);
        Assert.Equal(ReportRowEmphasis.Notable, row.Emphasis);
    }

    [Theory]
    [InlineData("Before clearing files", true)]
    [InlineData("", false)]
    [InlineData("line\nbreak", false)]
    public void ARestorePointNameIsPlainAndShort(string description, bool accepted) =>
        Assert.Equal(accepted, AdminJobs.IsRestorePointName(description));

    [Fact]
    public void ARestorePointNameHasALimit() => Assert.False(AdminJobs.IsRestorePointName(new string('a', 201)));
}

public class AdminHelperLifetimeTests
{
    [Theory]
    [InlineData(Microsoft.Win32.SessionSwitchReason.SessionLock, true)]
    [InlineData(Microsoft.Win32.SessionSwitchReason.SessionLogoff, true)]
    [InlineData(Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect, true)]
    [InlineData(Microsoft.Win32.SessionSwitchReason.RemoteDisconnect, true)]
    [InlineData(Microsoft.Win32.SessionSwitchReason.SessionUnlock, false)]
    public void LockingOrLeavingEndsAdmin(Microsoft.Win32.SessionSwitchReason reason, bool ends) =>
        Assert.Equal(ends, AdminHelperProgram.EndsAdmin(reason));

    [Theory]
    [InlineData()]
    [InlineData("some-other-pipe", "1")]
    [InlineData("RoninVitals-admin-0123456789abcdef0123456789abcdef", "not-a-number")]
    public void TheHelperRefusesToStartOnArgumentsItDidNotExpect(params string[] arguments) =>
        Assert.Equal(1, AdminHelperProgram.Run(arguments));
}
