using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

/// <summary>The rules behind the "A drive might be failing" card: Windows' drive status, the drives' own monitoring, logged drive errors and drive-related crashes.</summary>
public class DriveFailureRulesTests
{
    // ── Windows' verdict plus its operational status ────────────────────────

    [Theory]
    [InlineData(0, new[] { 2 }, DriveHealthLevel.Healthy)]
    [InlineData(0, new[] { 11 }, DriveHealthLevel.Healthy)]
    [InlineData(1, new[] { 2 }, DriveHealthLevel.Warning)]
    [InlineData(2, new[] { 2 }, DriveHealthLevel.Unhealthy)]
    [InlineData(0, new[] { 5 }, DriveHealthLevel.Unhealthy)]
    [InlineData(0, new[] { 13 }, DriveHealthLevel.Warning)]
    [InlineData(0, new[] { 3 }, DriveHealthLevel.Warning)]
    public void JudgeDiskStatus_TakesTheWorseOfHealthAndOperationalStatus(int healthCode, int[] statusCodes, DriveHealthLevel expected) =>
        Assert.Equal(expected, DriveRules.JudgeDiskStatus(healthCode, statusCodes));

    [Fact]
    public void JudgeDiskStatus_ADriveThatReportsNothingIsUnknownNotHealthy() =>
        Assert.Equal(DriveHealthLevel.Unknown, DriveRules.JudgeDiskStatus(healthCode: null, statusCodes: []));

    [Fact]
    public void JudgeDiskStatus_AStatusConcernStillCountsWhenHealthIsMissing() =>
        Assert.Equal(DriveHealthLevel.Warning, DriveRules.JudgeDiskStatus(healthCode: null, statusCodes: [13]));

    [Fact]
    public void DescribeConcern_NamesTheStatusThatRaisedIt() =>
        Assert.Equal("predictive failure", DriveRules.DescribeConcern(DriveHealthLevel.Unhealthy, [2, 5]));

    [Fact]
    public void DescribeConcern_FallsBackToTheHealthVerdictWhenNoStatusIsAlarming()
    {
        Assert.Equal("unhealthy", DriveRules.DescribeConcern(DriveHealthLevel.Unhealthy, [2]));
        Assert.Equal("warning", DriveRules.DescribeConcern(DriveHealthLevel.Warning, [2]));
    }

    private static PhysicalDiskDetail Disk(string name, DriveHealthLevel health = DriveHealthLevel.Healthy, int[]? statusCodes = null, params string[] letters) =>
        new(name, MediaTypeCode: 3, BusTypeCode: 11, SizeBytes: 4_000_787_030_016, health, statusCodes ?? [2], letters);

    [Fact]
    public void BuildHealthTables_ShowsLettersTypeConnectionAndSizeSoTheReaderCanTellDrivesApart()
    {
        var table = Assert.Single(DriveRules.BuildHealthTables([Disk("ST4000DM004", letters: ["F:"])]));

        var row = Assert.Single(table.Rows);
        Assert.Equal(["ST4000DM004", "F:", "Hard drive", "SATA", "4 TB", "Healthy"], row.Cells);
        Assert.Equal(ReportRowEmphasis.Normal, row.Emphasis);
    }

    [Fact]
    public void BuildHealthTables_PutsAFailingDriveFirstAndHighlightsItWithTheReason()
    {
        var table = Assert.Single(DriveRules.BuildHealthTables(
        [
            Disk("Alpha", letters: ["D:"]),
            Disk("Beta", DriveHealthLevel.Unhealthy, [2, 5], "E:"),
        ]));

        Assert.Equal("Beta", table.Rows[0].Cells[0]);
        Assert.Equal("Failing (predictive failure)", table.Rows[0].Cells[5]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
    }

    [Fact]
    public void BuildHealthTables_ADriveWithNoLetterSaysNone() =>
        Assert.Equal("None", Assert.Single(DriveRules.BuildHealthTables([Disk("Spare")])[0].Rows).Cells[1]);

    [Fact]
    public void BuildHealthTables_NoDrivesMeansNoTable() => Assert.Empty(DriveRules.BuildHealthTables([]));

    [Theory]
    [InlineData(1_000_204_886_016, "1 TB")]
    [InlineData(2_000_398_934_016, "2 TB")]
    [InlineData(500_107_862_016, "500 GB")]
    [InlineData(0, "Not reported")]
    public void DescribeSize_UsesTheSizeTheDriveIsSoldAs(long bytes, string expected) =>
        Assert.Equal(expected, DriveRules.DescribeSize(bytes));

    [Fact]
    public void NameDrivesByDiskNumber_JoinsTheNameAndLetters()
    {
        var names = DriveRules.NameDrivesByDiskNumber(
        [
            new DriveInventoryEntry("Samsung SSD 870 EVO", DriveMediaType.Ssd, ["H:"], DiskNumber: 3),
            new DriveInventoryEntry("Spare disk", DriveMediaType.Hdd, [], DiskNumber: 7),
            new DriveInventoryEntry("Number unknown", DriveMediaType.Hdd, ["Z:"]),
        ]);

        Assert.Equal("Samsung SSD 870 EVO (H:)", names[3]);
        Assert.Equal("Spare disk", names[7]);
        Assert.Equal(2, names.Count);
    }

    // ── Wear, temperature and uncorrected errors ────────────────────────────

    [Fact]
    public void JudgeReliability_WriteErrorsTheDriveCouldntFixAreAWarning()
    {
        var result = DriveRules.JudgeReliability([new DiskReliability("Disk", WearPercent: 5, TemperatureCelsius: 35, PowerOnHours: 1000, UncorrectedReadErrors: 0, UncorrectedWriteErrors: 2)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("read or write errors", result.ResultText);
    }

    [Fact]
    public void JudgeReliability_AnOlderCallerWithoutWriteCountersStillWorks()
    {
        var result = DriveRules.JudgeReliability([new DiskReliability("Disk", 5, 35, 1000, 0)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
    }

    [Fact]
    public void ParseReliability_ReadsWriteErrors()
    {
        var disks = DriveRules.ParseReliability("""[{"Name":"A","Wear":1,"Temperature":30,"PowerOnHours":10,"ReadErrorsUncorrected":0,"WriteErrorsUncorrected":4}]""");

        Assert.Equal(4, Assert.Single(disks).UncorrectedWriteErrors);
    }

    [Fact]
    public void BuildReliabilityTables_ShowsEveryCounterAndFlagsTheDrivesWorthALook()
    {
        var table = Assert.Single(DriveRules.BuildReliabilityTables(
        [
            new DiskReliability("Healthy one", 3, 35, 2_000, 0, 0),
            new DiskReliability("Old one", null, null, 50_000, null, null),
            new DiskReliability("Erroring one", 3, 35, 2_000, 0, 5),
        ]));

        Assert.Equal(["Healthy one", "3%", "35 °C", "83 days", "0", "0"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(["Old one", "Not reported", "Not reported", "5.7 years", "Not reported", "Not reported"], table.Rows[1].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[2].Emphasis);
    }

    // ── The drives' own monitoring (SMART) ──────────────────────────────────

    private sealed record SampleAttribute(byte Id, uint RawValue);

    private static byte[] BuildSmartData(params SampleAttribute[] attributes)
    {
        var data = new byte[362];
        for (var slot = 0; slot < attributes.Length; slot++)
        {
            var offset = 2 + slot * 12;
            data[offset] = attributes[slot].Id;
            BitConverter.GetBytes(attributes[slot].RawValue).CopyTo(data, offset + 5);
        }
        return data;
    }

    private static SmartDrive Drive(string name, bool? predicted = false, params (int Id, long Raw)[] counters) =>
        new(name, predicted, counters.Select(counter => new SmartAttribute(counter.Id, counter.Raw)).ToList());

    [Fact]
    public void ParseAttributes_ReadsTheIdAndTheRawCountOfEachFilledSlot()
    {
        var attributes = SmartRules.ParseAttributes(BuildSmartData(new SampleAttribute(5, 12), new SampleAttribute(197, 3), new SampleAttribute(9, 40_000)));

        Assert.Equal([5, 197, 9], attributes.Select(attribute => attribute.Id));
        Assert.Equal([12L, 3L, 40_000L], attributes.Select(attribute => attribute.RawValue));
    }

    [Fact]
    public void ParseAttributes_SkipsEmptySlotsAndToleratesShortData()
    {
        Assert.Empty(SmartRules.ParseAttributes(new byte[362]));
        Assert.Empty(SmartRules.ParseAttributes([]));
        Assert.Empty(SmartRules.ParseAttributes(new byte[10]));
    }

    [Fact]
    public void ParseAttributes_KeepsOnlyTheLowFourBytesOfAPackedRawCount()
    {
        var data = new byte[362];
        data[2] = 5;
        BitConverter.GetBytes(7u).CopyTo(data, 7);
        data[2 + 5 + 4] = 0xFF; // the top two raw bytes some makers use for extra detail
        data[2 + 5 + 5] = 0xFF;

        Assert.Equal(7, Assert.Single(SmartRules.ParseAttributes(data)).RawValue);
    }

    [Theory]
    [InlineData(@"SCSI\DISK&VEN_ST1000LM&PROD_048-2E7172\4&735D2F3&0&000200_0", @"SCSI\DISK&VEN_ST1000LM&PROD_048-2E7172\4&735D2F3&0&000200")]
    [InlineData(@"SCSI\DISK&VEN_NVME&PROD_WDC\5&8480C2B&0&000000_12", @"SCSI\DISK&VEN_NVME&PROD_WDC\5&8480C2B&0&000000")]
    [InlineData(@"SCSI\DISK&VEN_X&PROD_Y_Z\4&1&0&000000", @"SCSI\DISK&VEN_X&PROD_Y_Z\4&1&0&000000")]
    public void ToDevicePath_DropsOnlyTheTrailingInstanceNumber(string instanceName, string expected) =>
        Assert.Equal(expected, SmartRules.ToDevicePath(instanceName));

    [Fact]
    public void Judge_NoDrivesAnswering_IsExplainedAsNotChecked()
    {
        var result = SmartRules.Judge([]);

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("NVMe", result.ResultText);
    }

    [Fact]
    public void Judge_CleanDrivesPass()
    {
        var result = SmartRules.Judge([Drive("A", counters: [(5, 0), (197, 0), (198, 0)]), Drive("B", counters: [(5, 0)])]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("2 drives report no failure warning", result.ResultText);
    }

    [Fact]
    public void Judge_ADriveThatPredictsItsOwnFailureIsBadWhateverItsCounters()
    {
        var result = SmartRules.Judge([Drive("Old Seagate", predicted: true)]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Old Seagate says it expects to fail soon", result.ResultText);
        Assert.Contains("Back up", result.ResultText);
    }

    [Theory]
    [InlineData(197)]
    [InlineData(198)]
    public void Judge_SectorsItCantReadReliablyAreBad(int attributeId)
    {
        var result = SmartRules.Judge([Drive("Disk", counters: [(attributeId, 2)])]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("2 sectors it can't read reliably", result.ResultText);
    }

    [Fact]
    public void Judge_AFewRemappedSectorsAreAWarningAndManyAreBad()
    {
        Assert.Equal(CheckStatus.Warn, SmartRules.Judge([Drive("Disk", counters: [(5, 4)])]).Status);
        Assert.Equal(CheckStatus.Warn, SmartRules.Judge([Drive("Disk", counters: [(5, 99)])]).Status);
        Assert.Equal(CheckStatus.Bad, SmartRules.Judge([Drive("Disk", counters: [(5, 100)])]).Status);
    }

    [Fact]
    public void Judge_ReportedUncorrectableErrorsAreAWarning() =>
        Assert.Equal(CheckStatus.Warn, SmartRules.Judge([Drive("Disk", counters: [(187, 1)])]).Status);

    [Fact]
    public void Judge_CableErrorsAndAgeAloneDoNotRaiseAProblem() =>
        Assert.Equal(CheckStatus.Pass, SmartRules.Judge([Drive("Disk", counters: [(199, 500), (9, 60_000), (194, 40)])]).Status);

    [Fact]
    public void Judge_OneBadDriveAmongGoodOnesNamesOnlyTheBadOne()
    {
        var result = SmartRules.Judge([Drive("Good", counters: [(5, 0)]), Drive("Bad", counters: [(197, 1)])]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Bad has 1 sector it can't read", result.ResultText);
        Assert.DoesNotContain("Good", result.ResultText);
    }

    [Fact]
    public void SmartBuildTables_ShowsEachDrivesCountersAndHighlightsTheOnesWithProblems()
    {
        var table = Assert.Single(SmartRules.BuildTables(
        [
            Drive("Fine", counters: [(5, 0), (197, 0), (198, 0), (199, 3), (9, 17_520), (194, 0x0028_0024)]),
            Drive("Worn", counters: [(5, 8)]),
        ]));

        Assert.Equal(["Fine", "No", "0", "0", "0", "3", "2.0 years", "36 °C"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(["Worn", "No", "8", "Not reported", "Not reported", "Not reported", "Not reported", "Not reported"], table.Rows[1].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
    }

    [Fact]
    public void SmartBuildTables_NoDrivesMeansNoTable() => Assert.Empty(SmartRules.BuildTables([]));

    // ── Drive errors Windows logged ─────────────────────────────────────────

    private static readonly DateTime LoggedAt = new(2026, 12, 8, 14, 30, 0);

    private static StorageEvent Logged(StorageEventKind kind, int? diskNumber = null, int daysAgo = 0) => new(LoggedAt.AddDays(-daysAgo), kind, diskNumber);

    [Theory]
    [InlineData("disk", 7, StorageEventKind.BadBlock)]
    [InlineData("disk", 52, StorageEventKind.PredictedFailure)]
    [InlineData("disk", 153, StorageEventKind.RetriedRequest)]
    [InlineData("Ntfs", 55, StorageEventKind.FileSystemDamage)]
    [InlineData("Microsoft-Windows-Ntfs", 140, StorageEventKind.FileSystemDamage)]
    [InlineData("stornvme", 129, StorageEventKind.ResetToDevice)]
    [InlineData("DISK", 157, StorageEventKind.Disconnected)]
    public void Classify_RecognisesTheKnownEntries(string provider, int eventId, StorageEventKind expected) =>
        Assert.Equal(expected, StorageErrorRules.Classify(provider, eventId));

    [Theory]
    [InlineData("disk", 1)]
    [InlineData("Ntfs", 98)]
    [InlineData("Volsnap", 36)]
    public void Classify_IgnoresEntriesThatAreNotDriveTrouble(string provider, int eventId) =>
        Assert.Null(StorageErrorRules.Classify(provider, eventId));

    [Fact]
    public void BuildQuery_AsksForEveryKnownEntryWithinTheLookbackPeriod()
    {
        var query = StorageErrorRules.BuildQuery();

        Assert.Contains("Provider[@Name='disk'] and EventID=52", query);
        Assert.Contains("Provider[@Name='Microsoft-Windows-Ntfs'] and EventID=55", query);
        Assert.Contains("Provider[@Name='storahci'] and EventID=129", query);
        Assert.Contains($"<= {StorageErrorRules.LookbackDays * 86_400_000L}", query);
    }

    [Fact]
    public void FindDiskNumber_ReadsTheNumberFromTheDevicePathAmongTheEventFields()
    {
        Assert.Equal(2, StorageErrorRules.FindDiskNumber(["0x1f4", @"\Device\Harddisk2\DR2"]));
        Assert.Null(StorageErrorRules.FindDiskNumber(["0x1f4", "C:"]));
    }

    [Fact]
    public void JudgeErrors_NothingLoggedPasses() =>
        Assert.Equal(CheckStatus.Pass, StorageErrorRules.Judge([]).Status);

    [Fact]
    public void JudgeErrors_OneRetriedRequestIsAWarning()
    {
        var result = StorageErrorRules.Judge([Logged(StorageEventKind.RetriedRequest)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("1 read or write that had to be retried", result.ResultText);
    }

    [Fact]
    public void JudgeErrors_RepeatedRetriesBecomeAProblem()
    {
        var retries = Enumerable.Range(0, StorageErrorRules.RepeatedProblems).Select(day => Logged(StorageEventKind.RetriedRequest, daysAgo: day)).ToList();

        var result = StorageErrorRules.Judge(retries);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Back up", result.ResultText);
    }

    [Theory]
    [InlineData(StorageEventKind.BadBlock)]
    [InlineData(StorageEventKind.PredictedFailure)]
    [InlineData(StorageEventKind.FileSystemDamage)]
    [InlineData(StorageEventKind.HardwareError)]
    public void JudgeErrors_OneSeriousEntryIsEnoughToBeBad(StorageEventKind kind) =>
        Assert.Equal(CheckStatus.Bad, StorageErrorRules.Judge([Logged(kind)]).Status);

    [Fact]
    public void JudgeErrors_UnpluggingAnExternalDriveIsNotAProblem()
    {
        var result = StorageErrorRules.Judge([Logged(StorageEventKind.Disconnected), Logged(StorageEventKind.Disconnected)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("disconnected 2 times", result.ResultText);
    }

    [Fact]
    public void JudgeErrors_LeadsWithTheSeriousKindsAndNamesAtMostThree()
    {
        var result = StorageErrorRules.Judge(
        [
            Logged(StorageEventKind.RetriedRequest), Logged(StorageEventKind.RetriedRequest), Logged(StorageEventKind.RetriedRequest),
            Logged(StorageEventKind.BadBlock),
            Logged(StorageEventKind.ResetToDevice), Logged(StorageEventKind.PagingError), Logged(StorageEventKind.NotReady),
        ]);

        Assert.StartsWith("Windows logged 7 drive problems", result.ResultText);
        Assert.Contains("1 bad block, 3 reads or writes that had to be retried", result.ResultText);
    }

    [Fact]
    public void ErrorTables_NameTheDriveAndGroupRepeats()
    {
        var names = new Dictionary<int, string> { [2] = "ST1000DM010 (D:)" };

        var table = Assert.Single(StorageErrorRules.BuildTables(
        [
            Logged(StorageEventKind.RetriedRequest, diskNumber: 2, daysAgo: 3),
            Logged(StorageEventKind.RetriedRequest, diskNumber: 2, daysAgo: 1),
            Logged(StorageEventKind.BadBlock, diskNumber: 9),
            Logged(StorageEventKind.PagingError),
        ], names));

        Assert.Equal("A spot on the drive couldn't be read", table.Rows[0].Cells[0]);
        Assert.Equal("Disk 9", table.Rows[0].Cells[1]);
        var retried = table.Rows.Single(row => row.Cells[0].StartsWith("A read or write failed"));
        Assert.Equal(["A read or write failed and Windows tried again", "ST1000DM010 (D:)", "2", "7 Dec 2026, 14:30"], retried.Cells);
        Assert.Equal("Not stated", table.Rows.Single(row => row.Cells[0].StartsWith("Windows couldn't read part")).Cells[1]);
    }

    [Fact]
    public void ErrorTables_DisconnectsAreMutedAndNothingLoggedMeansNoTable()
    {
        var table = Assert.Single(StorageErrorRules.BuildTables([Logged(StorageEventKind.Disconnected)], new Dictionary<int, string>()));

        Assert.Equal(ReportRowEmphasis.Muted, Assert.Single(table.Rows).Emphasis);
        Assert.Empty(StorageErrorRules.BuildTables([], new Dictionary<int, string>()));
    }

    // ── Blue screens that point at a drive ──────────────────────────────────

    private static UnexpectedShutdown Crash(string stopCode, int daysAgo = 1) =>
        new(new DateTime(2026, 12, 8, 9, 0, 0).AddDays(-daysAgo), ShutdownCause.BlueScreen, stopCode);

    [Fact]
    public void StorageCrashes_NoCrashesPasses() =>
        Assert.Equal(CheckStatus.Pass, ShutdownRules.JudgeStorageCrashes([]).Status);

    [Fact]
    public void StorageCrashes_ACrashThatDoesntPointAtADriveIsMentionedButPasses()
    {
        var result = ShutdownRules.JudgeStorageCrashes([Crash("0xD1")]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("none of the stop codes point at a drive", result.ResultText);
    }

    [Theory]
    [InlineData("0x7A")]
    [InlineData("0x7a")]
    [InlineData("0x77")]
    [InlineData("0x24")]
    [InlineData("0x23")]
    [InlineData("0x7B")]
    public void StorageCrashes_AStopCodeAboutReadingFromADriveIsAWarning(string stopCode)
    {
        var result = ShutdownRules.JudgeStorageCrashes([Crash(stopCode)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("points at a drive", result.ResultText);
    }

    [Fact]
    public void StorageCrashes_RepeatedOnesAreAProblem()
    {
        var crashes = Enumerable.Range(1, ShutdownRules.RepeatedStorageCrashes).Select(day => Crash("0x7A", day)).ToList();

        Assert.Equal(CheckStatus.Bad, ShutdownRules.JudgeStorageCrashes(crashes).Status);
    }

    [Fact]
    public void StorageCrashes_PowerLossesAndButtonHoldsAreNotCrashes()
    {
        var shutdowns = new[]
        {
            new UnexpectedShutdown(new DateTime(2026, 12, 5), ShutdownCause.PowerLost, null),
            new UnexpectedShutdown(new DateTime(2026, 12, 4), ShutdownCause.PowerButtonHeld, null),
        };

        Assert.Equal("Windows hasn't crashed with a blue screen in the last 30 days.", ShutdownRules.JudgeStorageCrashes(shutdowns).ResultText);
        Assert.Empty(ShutdownRules.BuildStorageCrashTables(shutdowns));
    }

    [Fact]
    public void StorageCrashTables_ExplainEachStopCode()
    {
        var table = Assert.Single(ShutdownRules.BuildStorageCrashTables([Crash("0x7A"), Crash("0xD1", 2)]));

        var row = Assert.Single(table.Rows);
        Assert.Equal("0x7A", row.Cells[1]);
        Assert.Contains("kernel data", row.Cells[2]);
    }

    // ── Disk-check flag table ───────────────────────────────────────────────

    [Fact]
    public void DirtyTables_ShowTheFlagOnEveryDriveAndHighlightTheOnesThatNeedACheck()
    {
        var table = Assert.Single(BootRules.BuildDirtyTables([("C:", DirtyState.Clean), ("D:", DirtyState.Dirty), ("E:", DirtyState.Unknown)]));

        Assert.Equal(["C:", "Clean"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Equal("Flagged: needs a disk check", table.Rows[1].Cells[1]);
        Assert.Equal(ReportRowEmphasis.Muted, table.Rows[2].Emphasis);
        Assert.Empty(BootRules.BuildDirtyTables([]));
    }
}
