using System.IO;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>After the app closes: open the new version when setup worked, otherwise say so and reopen the old one.</summary>
public sealed class UpdateFinisherTests : IDisposable
{
    private sealed class Machine : IFinishMachine
    {
        public int ExitCode { get; init; }
        public string? InstalledRoot { get; init; }
        public bool Passes { get; init; } = true;
        public List<string> Steps { get; } = [];
        public List<string> Messages { get; } = [];

        public void WaitForExit(int processId) => Steps.Add($"wait {processId}");
        public (int ExitCode, string? InstalledRoot) RunSetup(FinishPlan plan) { Steps.Add("setup"); return (ExitCode, InstalledRoot); }
        public bool Verifies(string root) => Passes;
        public void ReplaceWithShortcut(string oldProgram, string newProgram) => Steps.Add($"shortcut {oldProgram} -> {newProgram}");
        public void MoveDriveRootCopy(string oldRoot, string newRoot) => Steps.Add($"move {oldRoot} -> {newRoot}");
        public void Start(string program, params string[] arguments) => Steps.Add(string.Join(' ', [$"start {program}", .. arguments]));
        public void Tell(string message) => Messages.Add(message);
    }

    private static FinishPlan Plan(string? target = @"C:\Apps\Ronin Vitals", string? oldProgram = null, string? oldRoot = null) =>
        new(@"C:\Temp\setup.exe", ["/VERYSILENT", "/DIR=C:\\Apps\\Ronin Vitals"], 42, @"C:\Old\RoninVitals.exe", @"C:\Logs\update.log", target, oldProgram, oldRoot);

    [Fact]
    public void Success_StartsTheNewCopy_AfterTheOldOneClosed()
    {
        var machine = new Machine();

        Assert.True(UpdateFinisher.Run(Plan(), machine));
        Assert.Equal(["wait 42", "setup", @"start C:\Apps\Ronin Vitals\RoninVitals.exe"], machine.Steps);
        Assert.Empty(machine.Messages);
    }

    [Fact]
    public void ASilentSetupThatGivesUp_IsNotCalledCancelled()
    {
        var machine = new Machine { ExitCode = 5 };

        UpdateFinisher.Run(Plan(), machine);

        Assert.Contains("didn't finish", Assert.Single(machine.Messages));
    }

    [Theory]
    [InlineData(1, "didn't finish")]
    [InlineData(2, "cancelled")]
    [InlineData(5, "cancelled")]
    public void FailureOrCancel_SaysSo_NamesTheLog_AndReopensTheOldCopy(int exitCode, string says)
    {
        var machine = new Machine { ExitCode = exitCode };

        Assert.False(UpdateFinisher.Run(Plan(oldProgram: @"C:\Old\RoninVitals.exe") with { SetupArguments = [] }, machine));
        Assert.Contains(says, Assert.Single(machine.Messages));
        Assert.Contains(@"C:\Logs\update.log", machine.Messages[0]);
        Assert.Equal(@"start C:\Old\RoninVitals.exe --skip-update-check", machine.Steps[^1]);
        Assert.DoesNotContain(machine.Steps, step => step.StartsWith("shortcut"));
    }

    [Fact]
    public void ANewCopyThatFailsItsCheck_KeepsTheOldOne()
    {
        var machine = new Machine { Passes = false };

        Assert.False(UpdateFinisher.Run(Plan(oldProgram: @"C:\Old\RoninVitals.exe"), machine));
        Assert.DoesNotContain(machine.Steps, step => step.StartsWith("shortcut"));
    }

    [Fact]
    public void AMove_ReplacesTheOldProgramWithAShortcut_ToWhereSetupInstalled()
    {
        var machine = new Machine { InstalledRoot = @"D:\Picked\Ronin Vitals" };

        UpdateFinisher.Run(Plan(target: null, oldProgram: @"C:\Old\RoninVitals.exe"), machine);

        Assert.Contains(@"shortcut C:\Old\RoninVitals.exe -> D:\Picked\Ronin Vitals\RoninVitals.exe", machine.Steps);
    }

    [Fact]
    public void AnOldProgramThatSetupInstalledOver_IsNeverDeleted()
    {
        var machine = new Machine { InstalledRoot = @"C:\Old" };

        UpdateFinisher.Run(Plan(target: null, oldProgram: @"C:\Old\RoninVitals.exe"), machine);

        Assert.DoesNotContain(machine.Steps, step => step.StartsWith("shortcut"));
    }

    [Fact]
    public void ThePlanSurvivesTheCommandLine()
    {
        var plan = Plan(oldRoot: @"E:\");

        var parsed = FinishPlan.Parse(plan.ToArguments());

        Assert.NotNull(parsed);
        Assert.Equal(plan.SetupArguments, parsed.SetupArguments);
        Assert.Equal(plan with { SetupArguments = parsed.SetupArguments }, parsed);
        Assert.Null(FinishPlan.Parse(["--skip-update-check"]));
    }

    [Theory]
    [InlineData(@"E:\", @"E:\Ronin Vitals")]
    [InlineData(@"E:\Tools\Ronin Vitals", @"E:\Tools\Ronin Vitals")]
    public void ACopyAtTheTopOfADrive_MovesIntoItsOwnFolder(string root, string expected)
    {
        Assert.Equal(expected, SetupRules.TargetRoot(root));
        Assert.Contains($"/DIR={expected}", SetupRules.Arguments(new SetupTarget(root, Portable: true, AddOnFolder: null)));
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "RoninVitalsMove-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Write(string relative)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, relative);
        return path;
    }

    [Fact]
    public void MovingOffADriveRoot_TakesTheData_AndDeletesOnlyOurOwnFiles()
    {
        var ours = Write(@"app\RoninVitals.dll");
        var theirs = Write(@"app\holiday.jpg");
        var other = Write("notes.txt");
        Write(@"Data\action-log.json");
        Write("portable.txt");
        Write(@"Ronin Vitals\app\RoninVitals.dll");

        DriveRootMove.Run(_root, Path.Combine(_root, "Ronin Vitals"));

        Assert.False(File.Exists(ours));
        Assert.True(File.Exists(theirs));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(Path.Combine(_root, @"Ronin Vitals\Data\action-log.json")));
        Assert.False(Directory.Exists(Path.Combine(_root, "Data")));
        Assert.False(File.Exists(Path.Combine(_root, "portable.txt")));
    }
}
