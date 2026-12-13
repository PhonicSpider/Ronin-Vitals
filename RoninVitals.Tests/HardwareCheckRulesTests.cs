using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

/// <summary>The rules behind the "check everything" hardware card: hardware errors, memory, graphics resets, devices with problems, battery and the parts list.</summary>
public class HardwareCheckRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 9, 0, 0);

    // ── Hardware errors Windows logged (WHEA) ──────────────────────────────

    private static HardwareErrorEvent Corrected(int eventId = 19, int daysAgo = 1) => new(Now.AddDays(-daysAgo), eventId, WasCorrected: true);

    private static HardwareErrorEvent Fatal(int eventId = 18, int daysAgo = 1) => new(Now.AddDays(-daysAgo), eventId, WasCorrected: false);

    [Fact]
    public void WheaQuery_AsksForTheWheaProviderAtErrorAndWarningLevel()
    {
        var query = WheaRules.BuildQuery();

        Assert.Contains("Microsoft-Windows-WHEA-Logger", query);
        Assert.Contains("Level=2", query);
        Assert.Contains("Level=3", query);
        Assert.Contains((30L * 86_400_000).ToString(), query);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void ToEvent_TreatsAnErrorLevelEntryAsFatalAndAWarningAsCorrected(int level, bool expectedCorrected) =>
        Assert.Equal(expectedCorrected, WheaRules.ToEvent(Now, 19, level).WasCorrected);

    [Theory]
    [InlineData(18, "the processor")]
    [InlineData(19, "the processor")]
    [InlineData(22, "memory")]
    [InlineData(47, "memory")]
    [InlineData(17, "a PCI or PCI Express bus")]
    [InlineData(26, "a PCI or PCI Express device")]
    [InlineData(20, "the AMD northbridge")]
    [InlineData(1, "a hardware component")]
    public void DescribeComponent_NamesThePartFromMicrosoftsEventDescription(int eventId, string expected) =>
        Assert.Equal(expected, WheaRules.DescribeComponent(eventId));

    [Fact]
    public void WheaJudge_NoEntriesIsAPass()
    {
        var result = WheaRules.Judge([]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("hasn't logged any hardware errors", result.ResultText);
    }

    [Fact]
    public void WheaJudge_OneFatalErrorIsBadAndSaysWhichPartReportedIt()
    {
        var result = WheaRules.Judge([Fatal(22)]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("1 fatal hardware error ", result.ResultText);
        Assert.Contains("memory", result.ResultText);
    }

    [Fact]
    public void WheaJudge_AFewCorrectedErrorsAreNormalAndStayAPass()
    {
        var result = WheaRules.Judge([Corrected(17), Corrected(17), Corrected(19)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("3 corrected hardware errors", result.ResultText);
        Assert.Contains("a few are normal", result.ResultText);
    }

    [Fact]
    public void WheaJudge_ManyCorrectedErrorsAreAWarning()
    {
        var events = Enumerable.Repeat(Corrected(17), WheaRules.RepeatedCorrectedErrors).ToList();

        Assert.Equal(CheckStatus.Warn, WheaRules.Judge(events).Status);
    }

    [Fact]
    public void WheaJudge_FewerCorrectedMemoryErrorsAreEnoughForAWarning()
    {
        var events = Enumerable.Repeat(Corrected(47), WheaRules.RepeatedCorrectedMemoryErrors).ToList();

        var result = WheaRules.Judge(events);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("3 of them came from memory", result.ResultText);
    }

    [Fact]
    public void WheaTables_ListFatalErrorsFirstAndHighlightThem()
    {
        var table = Assert.Single(WheaRules.BuildTables([Corrected(17), Corrected(17), Fatal(18)]));

        Assert.Equal(["The processor", "Not fixed (fatal)", "1", "9 Dec 2026, 09:00"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal("2", table.Rows[1].Cells[2]);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[1].Emphasis);
    }

    [Fact]
    public void WheaTables_AreEmptyWhenNothingWasLogged() => Assert.Empty(WheaRules.BuildTables([]));

    // ── Memory sticks ──────────────────────────────────────────────────────

    private const long SixteenGigabytes = 16L * 1024 * 1024 * 1024;

    private static MemoryModule Stick(string slot = "DIMM0", int rated = 3600, int running = 3600, int typeCode = 26, long capacity = SixteenGigabytes) =>
        new(slot, capacity, rated, running, typeCode, "CMW32GX4M2D3600C18");

    private static MemoryInstallation Installed(int slots, long? usableBytes = null, params MemoryModule[] sticks) =>
        new(sticks, slots, usableBytes ?? sticks.Sum(stick => stick.CapacityBytes));

    [Theory]
    [InlineData(26, "DDR4")]
    [InlineData(34, "DDR5")]
    [InlineData(24, "DDR3")]
    [InlineData(30, "LPDDR4")]
    public void DescribeType_NamesTheGeneration(int code, string expected) => Assert.Equal(expected, MemoryRules.DescribeType(code));

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(2)]
    public void DescribeType_LeavesAnUnknownCodeUnnamed(int? code) => Assert.Null(MemoryRules.DescribeType(code));

    [Theory]
    [InlineData(17_179_869_184L, "16 GB")]
    [InlineData(68_634_677_248L, "63.9 GB")]
    [InlineData(536_870_912L, "512 MB")]
    [InlineData(0L, "Not reported")]
    public void MemoryDescribeSize_CountsInBinaryUnits(long bytes, string expected) => Assert.Equal(expected, MemoryRules.DescribeSize(bytes));

    [Fact]
    public void JudgeInstalled_FullSpeedMemoryIsAPassThatSaysWhatIsInstalled()
    {
        var result = MemoryRules.JudgeInstalled(Installed(4, null, Stick("A0"), Stick("A1"), Stick("B0"), Stick("B1")));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Equal("64 GB of DDR4 memory in 4 sticks, running at 3600 MHz.", result.ResultText);
    }

    [Fact]
    public void JudgeInstalled_MemoryBelowItsRatedSpeedIsAWarningThatNamesTheBiosProfile()
    {
        var result = MemoryRules.JudgeInstalled(Installed(2, null, Stick("A0", rated: 3600, running: 2133), Stick("B0", rated: 3600, running: 2133)));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("can run at 3600 MHz but is running at 2133 MHz", result.ResultText);
        Assert.Contains("XMP, EXPO or DOCP", result.ResultText);
    }

    [Fact]
    public void JudgeInstalled_ASmallSpeedDifferenceIsNotBlamed() =>
        Assert.Equal(CheckStatus.Pass, MemoryRules.JudgeInstalled(Installed(2, null, Stick(rated: 3200, running: 3000))).Status);

    [Fact]
    public void JudgeInstalled_WindowsUsingMuchLessThanIsInstalledIsAWarning()
    {
        var result = MemoryRules.JudgeInstalled(Installed(2, usableBytes: SixteenGigabytes, Stick("A0"), Stick("B0")));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("Windows can use only 16 GB", result.ResultText);
    }

    [Fact]
    public void JudgeInstalled_AGraphicsChipBorrowingALittleIsNotAProblem() =>
        Assert.Equal(CheckStatus.Pass, MemoryRules.JudgeInstalled(Installed(2, usableBytes: (long)(2 * SixteenGigabytes * 0.95), Stick("A0"), Stick("B0"))).Status);

    [Fact]
    public void JudgeInstalled_MentionsEmptySlotsAndASingleStick()
    {
        var result = MemoryRules.JudgeInstalled(Installed(4, null, Stick("A0")));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("3 of 4 memory slots are empty", result.ResultText);
        Assert.Contains("second matching stick", result.ResultText);
    }

    [Fact]
    public void JudgeInstalled_WithNoSticksListedSaysSoWithoutBlamingTheMemory()
    {
        var result = MemoryRules.JudgeInstalled(Installed(0, usableBytes: SixteenGigabytes));

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("doesn't list the individual memory sticks", result.ResultText);
    }

    [Fact]
    public void JudgeInstalled_SticksAtDifferentSpeedsAreSaidToRunAtDifferentSpeeds()
    {
        var result = MemoryRules.JudgeInstalled(Installed(2, null, Stick("A0", rated: 3200, running: 3200), Stick("B0", rated: 3000, running: 3000)));

        Assert.Contains("running at different speeds", result.ResultText);
    }

    [Fact]
    public void InstalledTables_ListEachStickAndHighlightOneRunningSlow()
    {
        var table = Assert.Single(MemoryRules.BuildInstalledTables(Installed(4, null, Stick("A0"), Stick("B0", rated: 3600, running: 2133))));

        Assert.Equal(["A0", "16 GB", "DDR4", "3600 MHz", "3600 MHz", "CMW32GX4M2D3600C18"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Contains("4 memory slots", table.Note);
    }

    // ── Windows' own memory test ───────────────────────────────────────────

    private static MemoryTestRun TestRun(MemoryTestOutcome outcome, int daysAgo = 3) => new(Now.AddDays(-daysAgo), outcome);

    [Theory]
    [InlineData(1101, MemoryTestOutcome.FoundNoErrors)]
    [InlineData(1201, MemoryTestOutcome.FoundNoErrors)]
    [InlineData(1102, MemoryTestOutcome.FoundErrors)]
    [InlineData(1202, MemoryTestOutcome.FoundErrors)]
    [InlineData(1103, MemoryTestOutcome.Cancelled)]
    [InlineData(1104, MemoryTestOutcome.CouldNotFinish)]
    public void ClassifyTest_ReadsMicrosoftsEventNumbers(int eventId, MemoryTestOutcome expected) =>
        Assert.Equal(expected, MemoryRules.ClassifyTest(eventId));

    [Fact]
    public void ClassifyTest_IgnoresOtherEventsFromTheSameSource() => Assert.Null(MemoryRules.ClassifyTest(2001));

    [Fact]
    public void TestQuery_AsksForEveryResultEventInTheLastYear()
    {
        var query = MemoryRules.BuildTestQuery();

        Assert.Contains("Microsoft-Windows-MemoryDiagnostics-Results", query);
        Assert.Contains("EventID=1102", query);
        Assert.Contains("EventID=1201", query);
        Assert.Contains((365L * 86_400_000).ToString(), query);
    }

    [Fact]
    public void JudgeTests_NeverRunIsAPassThatExplainsWhatTheTestIsFor()
    {
        var result = MemoryRules.JudgeTests([]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("hasn't been run", result.ResultText);
    }

    [Fact]
    public void JudgeTests_ALatestTestWithErrorsIsBad()
    {
        var result = MemoryRules.JudgeTests([TestRun(MemoryTestOutcome.FoundNoErrors, 40), TestRun(MemoryTestOutcome.FoundErrors, 3)]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("7 Dec 2026", result.ResultText);
    }

    [Fact]
    public void JudgeTests_ACleanTestAfterAFailedOneIsAPassThatRemindsTheReaderToCheckTheReplacement()
    {
        var result = MemoryRules.JudgeTests([TestRun(MemoryTestOutcome.FoundErrors, 40), TestRun(MemoryTestOutcome.FoundNoErrors, 3)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("found no errors", result.ResultText);
        Assert.Contains("did find errors", result.ResultText);
    }

    [Fact]
    public void JudgeTests_ACancelledTestSaysNothingAboutTheMemory()
    {
        var result = MemoryRules.JudgeTests([TestRun(MemoryTestOutcome.FoundErrors, 40), TestRun(MemoryTestOutcome.Cancelled, 3)]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("(31 Oct 2026)", result.ResultText);
    }

    [Fact]
    public void TestTables_ShowNewestFirstAndHighlightFailures()
    {
        var table = Assert.Single(MemoryRules.BuildTestTables([TestRun(MemoryTestOutcome.FoundNoErrors, 40), TestRun(MemoryTestOutcome.FoundErrors, 3)]));

        Assert.Equal(["7 Dec 2026", "Hardware errors found"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Muted, table.Rows[1].Emphasis);
    }

    // ── Graphics driver restarts ───────────────────────────────────────────

    private static GraphicsReset Reset(string driver = "nvlddmkm", int daysAgo = 2) => new(Now.AddDays(-daysAgo), driver);

    [Fact]
    public void GraphicsQuery_AsksForDisplayEvent4101InTheLastThirtyDays()
    {
        var query = GraphicsResetRules.BuildQuery();

        Assert.Contains("Provider[@Name='Display']", query);
        Assert.Contains("EventID=4101", query);
        Assert.Contains((30L * 86_400_000).ToString(), query);
    }

    [Fact]
    public void ToReset_TakesTheDriverNameFromTheFirstValueOfTheEntry() =>
        Assert.Equal("nvlddmkm", GraphicsResetRules.ToReset(Now, ["nvlddmkm", "Display"]).Driver);

    [Fact]
    public void ToReset_FallsBackWhenTheEntryDoesNotNameTheDriver() =>
        Assert.Equal("the graphics driver", GraphicsResetRules.ToReset(Now, []).Driver);

    [Theory]
    [InlineData("nvlddmkm", "NVIDIA graphics driver")]
    [InlineData("amdkmdag", "AMD graphics driver")]
    [InlineData("igfxnd", "Intel graphics driver")]
    [InlineData("somedriver", "Graphics driver (somedriver)")]
    [InlineData("the graphics driver", "Graphics driver")]
    public void DescribeDriver_NamesTheMakeBehindTheFileName(string driver, string expected) =>
        Assert.Equal(expected, GraphicsResetRules.DescribeDriver(driver));

    [Fact]
    public void GraphicsJudge_NoResetsIsAPass() => Assert.Equal(CheckStatus.Pass, GraphicsResetRules.Judge([]).Status);

    [Fact]
    public void GraphicsJudge_OneOrTwoResetsAreAWarning()
    {
        var result = GraphicsResetRules.Judge([Reset(daysAgo: 2), Reset(daysAgo: 9)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("2 times", result.ResultText);
        Assert.Contains("latest: 8 Dec", result.ResultText);
    }

    [Fact]
    public void GraphicsJudge_RepeatedResetsAreBad() =>
        Assert.Equal(CheckStatus.Bad, GraphicsResetRules.Judge([Reset(), Reset(), Reset()]).Status);

    [Fact]
    public void GraphicsTables_CountResetsPerDriver()
    {
        var table = Assert.Single(GraphicsResetRules.BuildTables([Reset("nvlddmkm"), Reset("nvlddmkm"), Reset("amdkmdag")]));

        Assert.Equal(["NVIDIA graphics driver", "2", "8 Dec 2026, 09:00"], table.Rows[0].Cells);
        Assert.Equal(2, table.Rows.Count);
    }

    // ── Devices with problems ──────────────────────────────────────────────

    [Theory]
    [InlineData(0, false)]
    [InlineData(22, false)]
    [InlineData(45, false)]
    [InlineData(47, false)]
    [InlineData(28, true)]
    [InlineData(43, true)]
    public void IsFault_IgnoresDevicesTurnedOffOnPurposeOrNotPluggedIn(int code, bool expected) =>
        Assert.Equal(expected, DeviceProblemRules.IsFault(code));

    [Fact]
    public void DeviceJudge_NoProblemsIsAPass() => Assert.Equal(CheckStatus.Pass, DeviceProblemRules.Judge([]).Status);

    [Fact]
    public void DeviceJudge_ADeviceTurnedOffOnPurposeIsNotAProblem() =>
        Assert.Equal(CheckStatus.Pass, DeviceProblemRules.Judge([new DeviceProblem("Old webcam", "Camera", 22)]).Status);

    [Fact]
    public void DeviceJudge_AMissingDriverOnAnOrdinaryDeviceIsAWarning()
    {
        var result = DeviceProblemRules.Judge([new DeviceProblem("Unknown device", null, 28), new DeviceProblem("USB Composite Device", "USB", 43)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("2 devices", result.ResultText);
        Assert.Contains("Unknown device, USB Composite Device", result.ResultText);
    }

    [Theory]
    [InlineData("Display")]
    [InlineData("DiskDrive")]
    [InlineData("SCSIAdapter")]
    [InlineData("HDC")]
    public void DeviceJudge_AProblemOnTheGraphicsCardOrAStorageDeviceIsBad(string deviceClass) =>
        Assert.Equal(CheckStatus.Bad, DeviceProblemRules.Judge([new DeviceProblem("Something", deviceClass, 43)]).Status);

    [Theory]
    [InlineData(28, "has no driver installed")]
    [InlineData(10, "can't start")]
    [InlineData(43, "stopped itself after reporting a problem")]
    [InlineData(99, "has a problem (code 99)")]
    public void DescribeCode_ReadsAfterTheDevicesName(int code, string expected) => Assert.Equal(expected, DeviceProblemRules.DescribeCode(code));

    [Theory]
    [InlineData("Display", "Graphics")]
    [InlineData("hdc", "Drive controller")]
    [InlineData(null, "Other")]
    [InlineData("Printer", "Printer")]
    public void DescribeClass_UsesPlainWords(string? deviceClass, string expected) => Assert.Equal(expected, DeviceProblemRules.DescribeClass(deviceClass));

    [Fact]
    public void DeviceTables_PutCriticalDevicesFirstAndLeaveOutNonFaults()
    {
        var table = Assert.Single(DeviceProblemRules.BuildTables(
        [
            new DeviceProblem("USB Composite Device", "USB", 43),
            new DeviceProblem("NVIDIA GeForce RTX 3070", "Display", 28),
            new DeviceProblem("Old webcam", "Camera", 22),
        ]));

        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(["NVIDIA GeForce RTX 3070", "Graphics", "Has no driver installed", "28"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[1].Emphasis);
    }

    [Fact]
    public void DeviceTables_AreEmptyWhenOnlyNonFaultsWereFound() =>
        Assert.Empty(DeviceProblemRules.BuildTables([new DeviceProblem("Old webcam", "Camera", 22)]));

    // ── Battery ────────────────────────────────────────────────────────────

    private static BatteryReading Battery(long? design, long? full, int? cycles = 120, int? charge = 80) => new(design, full, cycles, charge);

    [Fact]
    public void HealthPercent_IsTheFullChargeAgainstTheDesign() =>
        Assert.Equal(80.0, BatteryRules.HealthPercent(Battery(50_000, 40_000)));

    [Theory]
    [InlineData(null, 40_000L)]
    [InlineData(50_000L, null)]
    [InlineData(0L, 40_000L)]
    [InlineData(50_000L, 0L)]
    public void HealthPercent_IsUnknownWhenABatteryDoesNotReportBothFigures(long? design, long? full) =>
        Assert.Null(BatteryRules.HealthPercent(Battery(design, full)));

    [Fact]
    public void HealthPercent_NeverGoesAboveOneHundredWhenFirmwareReportsMoreThanTheDesign() =>
        Assert.Equal(100.0, BatteryRules.HealthPercent(Battery(50_000, 52_500)));

    [Fact]
    public void BatteryJudge_AZeroFullChargeFromTheFirmwareIsNotBlamedOnTheBattery()
    {
        var result = BatteryRules.Judge(Battery(50_000, 0));

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("can't be checked", result.ResultText);
    }

    [Fact]
    public void BatteryJudge_AHealthyBatteryIsAPassThatGivesTheWattHours()
    {
        var result = BatteryRules.Judge(Battery(50_000, 45_000));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("90%", result.ResultText);
        Assert.Contains("45 Wh of 50 Wh", result.ResultText);
    }

    [Theory]
    [InlineData(35_000L, CheckStatus.Pass)]
    [InlineData(34_000L, CheckStatus.Warn)]
    [InlineData(25_000L, CheckStatus.Warn)]
    [InlineData(24_000L, CheckStatus.Bad)]
    public void BatteryJudge_WarnsBelowSeventyPercentAndFailsBelowFifty(long fullCharge, CheckStatus expected) =>
        Assert.Equal(expected, BatteryRules.Judge(Battery(50_000, fullCharge)).Status);

    [Fact]
    public void BatteryJudge_ABatteryThatDoesNotSayWhatItHoldsIsNotBlamed()
    {
        var result = BatteryRules.Judge(Battery(null, null));

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("can't be checked", result.ResultText);
    }

    [Fact]
    public void BatteryTables_ShowCapacityHealthCyclesAndCharge()
    {
        var table = Assert.Single(BatteryRules.BuildTables(Battery(50_000, 30_000, cycles: 412, charge: 64)));

        Assert.Equal(["Held when new", "50 Wh"], table.Rows[0].Cells);
        Assert.Equal(["Holds now (fully charged)", "30 Wh"], table.Rows[1].Cells);
        Assert.Equal(["Health", "60%"], table.Rows[2].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[2].Emphasis);
        Assert.Equal(["Charge cycles", "412"], table.Rows[3].Cells);
        Assert.Equal(["Charge right now", "64%"], table.Rows[4].Cells);
    }

    [Fact]
    public void BatteryTables_SayNotReportedForFiguresTheBatteryDoesNotGive()
    {
        var table = Assert.Single(BatteryRules.BuildTables(Battery(null, null, cycles: 0, charge: null)));

        Assert.All(table.Rows, row => Assert.Equal("Not reported", row.Cells[1]));
    }

    // ── The parts list ─────────────────────────────────────────────────────

    private static HardwareSummary Parts(DateTime? biosDate = null, string computerModel = "G436") => new(
        ComputerMaker: "MicroElectronics",
        ComputerModel: computerModel,
        Processor: "Intel(R) Core(TM) i7-10700K CPU @ 3.80GHz",
        ProcessorCores: 8,
        ProcessorThreads: 16,
        UsableMemoryBytes: 68_634_677_248,
        Graphics: [new GraphicsAdapterInfo("NVIDIA GeForce RTX 3070", "32.0.16.1088", new DateTime(2026, 7, 21))],
        BoardMaker: "Micro-Star International Co., Ltd.",
        BoardModel: "Z490 PLUS (MS-7C98)",
        BiosVersion: "1.M1",
        BiosDate: biosDate ?? new DateTime(2020, 7, 1));

    [Theory]
    [InlineData("Intel(R) Core(TM) i7-10700K CPU @ 3.80GHz", "Intel Core i7-10700K @ 3.80GHz")]
    [InlineData("AMD Ryzen 7 5800X 8-Core Processor", "AMD Ryzen 7 5800X 8-Core Processor")]
    public void TidyProcessorName_DropsTheTrademarkMarksAndTheWordCpu(string name, string expected) =>
        Assert.Equal(expected, HardwareSummaryRules.TidyProcessorName(name));

    [Theory]
    [InlineData("To Be Filled By O.E.M.", true)]
    [InlineData("System Product Name", true)]
    [InlineData("System manufacturer", true)]
    [InlineData("Default string", true)]
    [InlineData("G436", false)]
    public void IsPlaceholder_SpotsWhatAPcMakerLeftUnfilled(string text, bool expected) =>
        Assert.Equal(expected, HardwareSummaryRules.IsPlaceholder(text));

    [Theory]
    [InlineData("Microsoft Remote Display Adapter", true)]
    [InlineData("Virtual Desktop Monitor", true)]
    [InlineData("Citrix Indirect Display Adapter", true)]
    [InlineData("Microsoft Basic Render Driver", true)]
    [InlineData("NVIDIA GeForce RTX 3070", false)]
    [InlineData("Intel(R) UHD Graphics", false)]
    [InlineData("Microsoft Basic Display Adapter", false)]
    public void IsVirtualAdapter_SetsAsideRemoteAndVirtualDisplays(string name, bool expected) =>
        Assert.Equal(expected, HardwareSummaryRules.IsVirtualAdapter(name));

    [Fact]
    public void SummaryJudge_NamesTheProcessorMemoryAndGraphicsCardAndNeverRaisesAProblem()
    {
        var result = HardwareSummaryRules.Judge(Parts());

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Equal("Intel Core i7-10700K @ 3.80GHz, 63.9 GB of memory, NVIDIA GeForce RTX 3070.", result.ResultText);
    }

    [Theory]
    [InlineData(2020, 7, 1, 2026, 12, 10, "6 years old")]
    [InlineData(2025, 12, 10, 2026, 12, 10, "1 year old")]
    [InlineData(2026, 9, 1, 2026, 12, 10, "3 months old")]
    [InlineData(2026, 11, 20, 2026, 12, 10, "1 month old")]
    [InlineData(2026, 12, 5, 2026, 12, 10, "under a month old")]
    public void DescribeAge_UsesWholeYearsOnceItIsAYearOld(int year, int month, int day, int nowYear, int nowMonth, int nowDay, string expected) =>
        Assert.Equal(expected, HardwareSummaryRules.DescribeAge(new DateTime(year, month, day), new DateTime(nowYear, nowMonth, nowDay)));

    [Fact]
    public void SummaryTables_ListEachPartWithTheBiosAge()
    {
        var table = Assert.Single(HardwareSummaryRules.BuildTables(Parts(), Now));

        Assert.Equal(["Computer", "MicroElectronics G436"], table.Rows[0].Cells);
        Assert.Equal(["Processor", "Intel Core i7-10700K @ 3.80GHz (8 cores, 16 threads)"], table.Rows[1].Cells);
        Assert.Equal(["Memory", "63.9 GB usable"], table.Rows[2].Cells);
        Assert.Equal(["Graphics", "NVIDIA GeForce RTX 3070 (driver 32.0.16.1088, dated 21 Jul 2026)"], table.Rows[3].Cells);
        Assert.Equal(["Motherboard", "Micro-Star International Co., Ltd. Z490 PLUS (MS-7C98)"], table.Rows[4].Cells);
        Assert.Equal(["BIOS", "1.M1, 1 Jul 2020, 6 years old"], table.Rows[5].Cells);
    }

    [Fact]
    public void SummaryTables_LeaveOutPlaceholderText()
    {
        var parts = Parts() with { ComputerMaker = "System manufacturer", ComputerModel = "System Product Name" };

        var table = Assert.Single(HardwareSummaryRules.BuildTables(parts, Now));

        Assert.DoesNotContain(table.Rows, row => row.Cells[0] == "Computer");
    }

    [Fact]
    public void SummaryJudge_WithNothingReadSaysSoAndStillPasses()
    {
        var empty = new HardwareSummary("", "", "", 0, 0, 0, [], "", "", "", null);

        Assert.Equal(CheckStatus.Pass, HardwareSummaryRules.Judge(empty).Status);
        Assert.Empty(HardwareSummaryRules.BuildTables(empty, Now));
    }
}
