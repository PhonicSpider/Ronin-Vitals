# Ronin Vitals Analyzer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add an Analyzer screen to Ronin Vitals that scans a drive or folder with Disk Manager's engine (copied and trimmed), shows the result as a tree, and has a place for tools and a read-only activity panel.

**Architecture:** The engine lives in `RoninVitals/Analyzer/` (namespace `RoninVitals.Analyzer`) with no reference to any Vitals screen. A thin `AnalyzerViewModel` runs scans through an `IAnalyzerScanner`, keeps a state machine, and feeds an `ActivityLog`. The view is a new Vitals-styled screen wired like the Debloat screen. Tools are `AnalyzerTool` entries in a catalog the screen reads.

**Tech Stack:** C# / .NET 8, WPF, CommunityToolkit.Mvvm, xUnit. No new packages.

**Spec:** `docs/analyzer-design.md`. The engine source is `the Ronin Disk Manager project's Engine\` and `Models\DiskNode.cs`. Read both the spec and the source files named in a task before starting it.

## Global Constraints

- WPF on .NET 8, MVVM with CommunityToolkit.Mvvm. No new NuGet package.
- Keep `requireAdministrator` in `app.manifest`. Add `<longPathAware>` (Disk Manager's manifest has the exact element).
- The 32-bit and 64-bit builds are both published. The window minimum is 860 by 620 and the screen must be usable there.
- Read-only. No move, copy, delete or cleanup. The scan opens the volume for reading only. The activity panel has no input box.
- Code standards: short comments, real names (no `ct`, `ex`, `fi`, `di`, `kv` and the like), named records instead of tuples in production code, a pure rules class beside a thin machine-access class. Drop Disk Manager's box-drawing comment banners.
- Accessibility: every control named, headings marked, focus lands somewhere useful, results announced once through `LiveRegion`, no hover-only information, no control that disables itself while it works (use `AllowConcurrentExecutions = true` with a guard, as in 0.4.2).
- Nothing in the Analyzer, its tests or its docs refers to any unreleased or private part of the product.
- Repo files use CRLF line endings. New files must be saved with CRLF.
- Do not commit, push, tag or bump the version unless the owner asks. Each task ends at a checkpoint where the whole suite passes, not at a commit.
- Build and test with the scratch artifacts path, because the owner's running exe locks `bin\Debug`:
  `dotnet test RoninVitals.Tests/RoninVitals.Tests.csproj --artifacts-path "<scratchpad>/artifacts" -nologo -v q`
- Do not click, launch or screenshot the app window while changing code. Verify with build and tests. Live checks are in Task 11 and only when the owner asks.

## Review Focus

Inputs and conditions the spec implies but no obvious test covers. Each has a test in the task that owns the code.

- A path pasted from Explorer's "Copy as path" arrives wrapped in double quotes, sometimes with trailing spaces. It must scan the same as the bare path. (Task 3)
- `C:` with no backslash means "the current folder on C" to Windows. It must be treated as the drive root `C:\`. (Task 3)
- A folder the account cannot read, or one that vanishes mid-scan, must be logged and skipped, and the scan must still finish with what it found. (Task 2)
- Pressing Scan twice, or Scan then Cancel then Scan quickly, must never run two scans at once or leave the state stuck on Scanning. (Task 6)
- A drive with no media (empty card reader), a not-ready drive, or a network drive must not appear in the drop-down as scannable or crash the list. (Task 3)

---

### Task 1: Core engine types and helpers

**Files:**
- Create: `RoninVitals/Analyzer/Engine/DiskNode.cs`, `RoninVitals/Analyzer/Engine/FileSystemHelpers.cs`, `RoninVitals/Analyzer/Engine/SizeText.cs`
- Test: `RoninVitals.Tests/Analyzer/FileSystemHelpersTests.cs`, `RoninVitals.Tests/Analyzer/SizeTextTests.cs`

**Interfaces:**
- Produces: `DiskNode` (same members as Disk Manager's: `Name`, `FullPath`, `IsDirectory`, `SizeBytes`, `LastWriteUtc`, `Parent`, `Children`); `FileSystemHelpers.IsReparsePoint(FileSystemInfo)`, `.ToExtendedPath(string)`, `.ExceedsLegacyMaxPath(string)`, `.MatchesQuery(string name, string query)`; `SizeText.Describe(long bytes) -> string`; `ScanProgress(long ItemsCounted, long BytesCounted, string CurrentPath)` record (in `ScanProgress.cs`).

- [ ] **Step 1: Write the failing tests.** Port Disk Manager's `FileSystemHelpersTests` (read `RoninDiskManager.Tests/FileSystemHelpersTests.cs`) to the new namespace, dropping tests for `UseBinaryUnits`. Add `SizeTextTests`: `Describe(0)` is `"0 KB"`, `Describe(1536)` is `"2 KB"`, `Describe(8_700_000_000)` is `"8.1 GB"`, `Describe(1_099_511_627_776)` is `"1.0 TB"`.
- [ ] **Step 2: Run them and confirm they fail** (types missing).
- [ ] **Step 3: Copy `DiskNode` and the helper methods, renamed to the standards.** `SizeText.Describe` uses binary units (matches what Explorer shows) with KB, MB, GB and TB. There is no static unit switch.
- [ ] **Step 4: Run the tests and confirm they pass.**
- [ ] **Step 5: Checkpoint.** Run the whole suite. Leave changes uncommitted.

### Task 2: Directory walker scanner

**Files:**
- Create: `RoninVitals/Analyzer/Engine/DirectoryWalkScanner.cs`
- Test: `RoninVitals.Tests/Analyzer/DirectoryWalkScannerTests.cs`

**Interfaces:**
- Consumes: Task 1 (`DiskNode`, `FileSystemHelpers`, `ScanProgress`).
- Produces: `internal sealed class DirectoryWalkScanner { Task<DiskNode> ScanAsync(string rootPath, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken) }`.

- [ ] **Step 1: Write the failing tests** against a temporary folder tree built in the test: total size equals the sum of files; sizes aggregate into every parent; a folder with no files has size 0 and no children; cancelling a pre-cancelled token throws `OperationCanceledException`; progress reports at least once and `ItemsCounted` ends equal to the file count; a path that does not exist returns a root with size 0 and logs one skip line. For the unreadable-folder focus item: deny read on a subfolder through its ACL for the current user, scan, and assert the scan finishes, the other files are counted and one log line names the skipped folder; restore the ACL in a `finally`. For reparse points: create a junction with `cmd /c mklink /J`; if it cannot be created, return from the test early; assert its target's files are not counted twice.
- [ ] **Step 2: Run them and confirm they fail.**
- [ ] **Step 3: Port `FallbackScanEngine` as `DirectoryWalkScanner`.** Keep the behavior (reparse points added as zero-size directories and not entered, `EnumerateFileSystemInfos` so sizes come back with the listing, errors logged and skipped per folder). Replace the per-folder `IProgress<string>` with `IProgress<ScanProgress>`. Remove the empty `catch { }` around each entry: log the entry that failed instead.
- [ ] **Step 4: Run the tests and confirm they pass.**
- [ ] **Step 5: Checkpoint.** Whole suite passes.

### Task 3: Path rules and the drive list

**Files:**
- Create: `RoninVitals/Analyzer/AnalyzerTarget.cs`, `RoninVitals/Analyzer/AnalyzerPathRules.cs`, `RoninVitals/Analyzer/DriveChoice.cs`, `RoninVitals/Analyzer/DriveChoiceRules.cs`
- Test: `RoninVitals.Tests/Analyzer/AnalyzerPathRulesTests.cs`, `RoninVitals.Tests/Analyzer/DriveChoiceRulesTests.cs`

**Interfaces:**
- Produces:
  - `enum AnalyzerTargetKind { Drive, Folder, File }`
  - `record AnalyzerTarget(string FullPath, AnalyzerTargetKind Kind, string DriveRoot)`
  - `record AnalyzerPathResult(AnalyzerTarget? Target, string? Problem)` (exactly one is non-null)
  - `static class AnalyzerPathRules { static AnalyzerPathResult Resolve(string? typedText) }`
  - `record DriveChoice(string Root, string Label, long TotalBytes)` with `ToString()` returning `C:\ (Windows, 476 GB)`, or `C:\ (476 GB)` with no label
  - `static class DriveChoiceRules { static bool IsScannable(DriveType type, bool isReady, long totalBytes) ; static DriveChoice Describe(string root, string label, long totalBytes) ; static IReadOnlyList<DriveChoice> Choose(IEnumerable<DriveInfo> drives) }`

- [ ] **Step 1: Write the failing tests.** `Resolve`: `null`, empty and whitespace give a problem that says to pick a drive or type a folder; `"C:"` and `"c:"` resolve to a `Drive` target with `FullPath` `C:\`; `"C:\"` the same; a path wrapped in double quotes and with trailing spaces resolves like the bare path; an existing temp folder gives `Folder` with the right `DriveRoot`; an existing temp file gives `File`; a path that does not exist gives a problem naming the path; `\\.\C:` and `\\?\GLOBALROOT\Device\X` give a problem; environment variables are not expanded (`%TEMP%` is "does not exist"); a UNC path to a missing share gives the not-exist problem and does not hang (use a short timeout wrapper or skip UNC existence probing and return `Folder` only if `Directory.Exists`). `IsScannable`: true for `Fixed` and `Removable` when ready and the size is above 0; false for `Network`, `CDRom`, `Ram`, `NoRootDirectory`, a not-ready drive and a zero-size drive. `Describe` gives `C:\ (Windows, 476 GB)` and, with a blank label, `C:\ (476 GB)`. `Choose` is a thin loop over `DriveInfo` (try per drive, keep those `IsScannable`, letter order) and is exercised by one test that calls it with `DriveInfo.GetDrives()` and asserts it does not throw.
- [ ] **Step 2: Run them and confirm they fail.**
- [ ] **Step 3: Implement the signatures above.** `Resolve` trims whitespace and surrounding double quotes, normalizes a bare `X:` to `X:\`, rejects device prefixes, calls `Path.GetFullPath` inside a try that turns any exception into a problem, then classifies with `Directory.Exists` and `File.Exists`. `Choose` reads `DriveInfo` inside a try per drive so one broken drive cannot break the list.
- [ ] **Step 4: Run the tests and confirm they pass.**
- [ ] **Step 5: Checkpoint.** Whole suite passes.

### Task 4: NTFS volume scanner

**Files:**
- Create: `RoninVitals/Analyzer/Engine/NativeMethods.cs`, `RoninVitals/Analyzer/Engine/MftEntry.cs`, `RoninVitals/Analyzer/Engine/MftTreeBuilder.cs`, `RoninVitals/Analyzer/Engine/NtfsVolumeScanner.cs`
- Test: `RoninVitals.Tests/Analyzer/MftTreeBuilderTests.cs`

**Interfaces:**
- Consumes: Task 1 types.
- Produces: `internal sealed record MftEntry(ulong Frn, ulong ParentFrn, string Name, bool IsDirectory)`; `internal static class MftTreeBuilder { static DiskNode Build(IReadOnlyDictionary<ulong, MftEntry> entries, string volumeRoot, string scanRoot) }` (pure, no disk access); `internal sealed class NtfsVolumeScanner { Task<DiskNode> ScanAsync(string rootPath, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken) }`.

- [ ] **Step 1: Write the failing tests for `MftTreeBuilder`** with synthetic entries (a root, two folders, three files, one entry with a missing parent, one parent loop): the tree under `scanRoot` contains only that branch; entries outside it are absent; an orphan with a missing parent is dropped without throwing; a parent loop does not hang (the test times out at 5 seconds); names keep their case.
- [ ] **Step 2: Run them and confirm they fail.**
- [ ] **Step 3: Port `MftScanEngine`.** Read the whole source first. Split it: native enumeration and size gathering stay in `NtfsVolumeScanner`; the path cache and tree building move into the pure `MftTreeBuilder` (take the path-cache and tree code from the source's `BuildPathCache` and `BuildTree`). Keep `NativeMethods` as it is apart from naming. Keep the log lines. Report `ScanProgress` at the existing 200,000-entry steps and during size gathering. Rename everything to the standards. Do not change how it reads the volume.
- [ ] **Step 4: Run the tests and confirm they pass.**
- [ ] **Step 5: Add `<longPathAware xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">true</longPathAware>` to `RoninVitals/app.manifest`,** copying the element from Disk Manager's manifest. Build and confirm there are no manifest errors. Keep `requireAdministrator`.
- [ ] **Step 6: Checkpoint.** Whole suite passes.

### Task 5: Scan router and outcome

**Files:**
- Create: `RoninVitals/Analyzer/IAnalyzerScanner.cs`, `RoninVitals/Analyzer/AnalyzerScanner.cs`, `RoninVitals/Analyzer/ScanOutcome.cs`
- Test: `RoninVitals.Tests/Analyzer/AnalyzerScannerTests.cs`

**Interfaces:**
- Consumes: Tasks 2, 3, 4.
- Produces: `record ScanOutcome(DiskNode Root, string EngineName, TimeSpan Elapsed, long ItemCount)`; `interface IAnalyzerScanner { Task<ScanOutcome> ScanAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken); }`; `sealed class AnalyzerScanner : IAnalyzerScanner`.

- [ ] **Step 1: Write the failing tests** with engines injected through an internal constructor taking two delegates (ntfs and walker) and a `Func<string, string?> volumeFormatOf`: an NTFS format picks the NTFS delegate and `EngineName` is `"NTFS fast scan"`; any other format picks the walker (`"Directory walk"`); an NTFS delegate that throws a non-cancellation exception logs one line, falls back to the walker and reports the walker's name; an `OutOfMemoryException` from the NTFS delegate is treated the same way and the log line says it ran short of memory; a thrown `OperationCanceledException` is not swallowed; a failing format lookup assumes not NTFS and logs it; `ItemCount` counts every node under the root, and `Elapsed` is above zero.
- [ ] **Step 2: Run them and confirm they fail.**
- [ ] **Step 3: Implement `AnalyzerScanner`** from Disk Manager's `ScanEngine`, with the public constructor wiring the real engines and `DriveInfo.DriveFormat`.
- [ ] **Step 4: Run the tests and confirm they pass.**
- [ ] **Step 5: Add one test gated on the environment variable `ANALYZER_MEASURE_ROOT`** that returns immediately when it is unset, and otherwise scans that root with the real scanner and writes `EngineName`, `ItemCount`, elapsed time and `Process.GetCurrentProcess().PeakWorkingSet64` to the test output. It is for the manual checks in Task 11.
- [ ] **Step 6: Checkpoint.** Whole suite passes.

### Task 6: Activity log and the Analyzer view model

**Files:**
- Create: `RoninVitals/Analyzer/ActivityLog.cs`, `RoninVitals/ViewModels/AnalyzerViewModel.cs`, `RoninVitals/ViewModels/ScanNodeViewModel.cs`
- Test: `RoninVitals.Tests/Analyzer/ActivityLogTests.cs`, `RoninVitals.Tests/AnalyzerViewModelTests.cs`, `RoninVitals.Tests/ScanNodeViewModelTests.cs`

**Interfaces:**
- Consumes: `IAnalyzerScanner`, `AnalyzerPathRules`, `DriveChoice`, the existing `ConsoleLine` and `ConsoleLineKind`, `ICanLeave`.
- Produces:
  - `interface IAnalyzerLog { void Write(ConsoleLineKind kind, string text); }`
  - `sealed class ActivityLog : IAnalyzerLog { const int MaxLines = 2000; ObservableCollection<ConsoleLine> Lines; void Clear(); }` (safe to call `Write` from any thread; adds on the UI dispatcher when there is one)
  - `enum AnalyzerState { Idle, Scanning, Done, Cancelled, Failed }`
  - `sealed partial class AnalyzerViewModel : ObservableObject, ICanLeave` with `AnalyzerViewModel(Action navigateHome)` and an internal constructor `(Action navigateHome, IAnalyzerScanner scanner, Func<IReadOnlyList<DriveChoice>> listDrives, Func<UserFolderShortcuts?> listUserFolders)`; properties `State`, `TargetText`, `Drives`, `StateMessage`, `ProgressText`, `Root` (`ScanNodeViewModel?`), `Log` (`ActivityLog`), `IsLogHidden`, `PathProblem`, `Tools`, `SelectedTool`; commands `ScanCommand`, `CancelCommand`, `BackCommand`, `SelectToolCommand`, `CopyLogCommand`, `ToggleLogCommand`
  - `record UserFolderShortcuts(string Downloads, string Desktop, string Documents)`
  - `sealed class ScanNodeViewModel` with `Name`, `IsDirectory`, `SizeText`, `ShareFraction` (0 to 1 of its parent), `ShareText`, `AutomationName` (for example `Downloads, folder, 8.1 GB, 12 percent of its parent`), lazily created sorted `Children` (largest first), and `ToString()` returning `AutomationName`.

- [ ] **Step 1: Write the failing tests.**
  - `ActivityLogTests`: writing 2,005 lines keeps the last 2,000 with the oldest dropped; writes from 4 threads in parallel lose none (up to the cap) and do not throw; `Clear` empties it.
  - `ScanNodeViewModelTests`: children come back largest first and are created only when first read; `ShareFraction` is 0 for a zero-size parent; `AutomationName` reads as the example above and uses `file` for files.
  - `AnalyzerViewModelTests`, with a fake scanner that completes when told to: starts `Idle`; `Scan` with a bad path sets `PathProblem`, stays `Idle` and never calls the scanner; a good path goes `Scanning` then `Done`, sets `Root`, and sets a `StateMessage` like `Scanned C:\ in 4 seconds. 1,204,331 items.` through the existing live-region wording; `Cancel` while scanning goes `Cancelled` and keeps the previous `Root`; a scanner that throws goes `Failed` with a plain message and one log line holding the exception text; **pressing `Scan` twice while scanning calls the scanner once** and `ScanCommand.CanExecute` stays true while scanning (the button must stay enabled to keep focus); Scan, Cancel, Scan again quickly ends `Done` with the second result; `CanLeaveAsync` while scanning cancels the scan and returns true; `Back` calls `navigateHome`; the drive list is filled from `listDrives` and the user shortcuts are offered when `listUserFolders` returns them; the log's first line after a scan names the engine.
- [ ] **Step 2: Run them and confirm they fail.**
- [ ] **Step 3: Implement the types above.** The view model uses `[RelayCommand(AllowConcurrentExecutions = true)]` for `Scan` with an `if (State == Scanning) return;` guard. It runs the scan with a linked cancellation token, always catches, and routes every outcome into `State`. `Log` is fed by the engines' `Action<string>` and by view-model steps (target resolved, engine chosen). The public constructor wires `AnalyzerScanner`, `DriveChoiceRules.Choose(DriveInfo.GetDrives())` and `UserLocations.Resolve()`.
- [ ] **Step 4: Run the tests and confirm they pass.**
- [ ] **Step 5: Checkpoint.** Whole suite passes.

### Task 7: Analyzer screen, Home tile and navigation

**Files:**
- Create: `RoninVitals/Views/AnalyzerView.xaml`, `RoninVitals/Views/AnalyzerView.xaml.cs`
- Modify: `RoninVitals/ViewModels/HomeViewModel.cs`, `RoninVitals/ViewModels/ShellViewModel.cs`, `RoninVitals/Views/HomeView.xaml`, `RoninVitals/Views/MainWindow.xaml`
- Test: `RoninVitals.Tests/XamlLoadTests.cs` (add), `RoninVitals.Tests/ScreenReaderTests.cs` (update)

**Interfaces:**
- Consumes: `AnalyzerViewModel`, `LiveRegion`, the Debloat tile and `DebloatView` as the pattern.
- Produces: `HomeViewModel` gets an optional constructor parameter `Action? navigateToAnalyzer = null` (placed after `navigateToDebloat`) and `OpenAnalyzerCommand`; `ShellViewModel.NavigateToAnalyzer()` guarded by `LeaveGuard` like `NavigateToDebloat`; a `DataTemplate` for `AnalyzerViewModel` in `MainWindow.xaml`.

- [ ] **Step 1: Update and add failing tests.** In `ScreenReaderTests`, change `EveryButtonOnTheHomeScreenHasAName` to expect 8 buttons. Add `TheAnalyzerScreenLoads` to `XamlLoadTests` (`new AnalyzerView()` with a view model assigned). Add to `ScreenReaderTests`: every `Button` in the loaded `AnalyzerView` has a non-empty `AutomationProperties.Name`, and the screen's headline has heading level 1.
- [ ] **Step 2: Run them and confirm they fail.**
- [ ] **Step 3: Wire the Home tile** after Debloat Windows: title `Analyzer`, subtitle `See what is using the space on a drive or in a folder`, a simple placeholder icon path, `AutomationProperties.Name` and `HelpText` as the other tiles. Add `OpenAnalyzerCommand` and the shell navigation. Add the `DataTemplate`.
- [ ] **Step 4: Build `AnalyzerView.xaml`** from the layout in the spec: headline (style `Vitals.Text.Headline`, so it is a level 1 heading and gets focus on open) with a back button; an editable `ComboBox` bound to `Drives` and `TargetText`; Scan and Cancel buttons (`Vitals.PrimaryButton`); the path problem under the box; a state panel that shows the empty, scanning (with `ProgressText`), done, cancelled and failed text; a `TreeView` bound to `Root` that is virtualized and uses a `HierarchicalDataTemplate` showing name, size and a share bar; a `GridSplitter` between left and right columns; the activity panel at the bottom as a named list of `Log.Lines` using the existing `ConsoleLine` template look, with Copy and a Hide/Show bar (collapsed by default when the window is narrower than 1000). Use only existing style tokens. `StateMessage` is a `views:LiveRegion.Announces` TextBlock. The right column holds a placeholder `ContentControl` for Task 8. Name every control; the tree, the log and the splitters need `AutomationProperties.Name`.
- [ ] **Step 5: Run the new tests and confirm they pass,** then the whole suite.
- [ ] **Step 6: Checkpoint.** Build has 0 warnings. Whole suite passes.

### Task 8: Tool slot

**Files:**
- Create: `RoninVitals/Analyzer/AnalyzerTool.cs`, `RoninVitals/Analyzer/AnalyzerContext.cs`, `RoninVitals/Analyzer/AnalyzerToolCatalog.cs`
- Modify: `RoninVitals/ViewModels/AnalyzerViewModel.cs`, `RoninVitals/Views/AnalyzerView.xaml`
- Test: `RoninVitals.Tests/Analyzer/AnalyzerToolCatalogTests.cs`, `RoninVitals.Tests/AnalyzerViewModelTests.cs` (add), `RoninVitals.Tests/ScreenReaderTests.cs` (add)

**Interfaces:**
- Produces:
  - `record AnalyzerTool(string Id, string Title, string Description, string IconPathData, bool NeedsScan, Func<AnalyzerContext, object> CreatePanel)` with `ToString()` returning `Title`
  - `record AnalyzerContext(DiskNode? ScanRoot, Action<DiskNode?> Select, IAnalyzerLog Log, CancellationToken CancellationToken)`
  - `static class AnalyzerToolCatalog { static IReadOnlyList<AnalyzerTool> All { get; } }` (empty in this build)
  - On the view model: an internal constructor overload taking `IReadOnlyList<AnalyzerTool> tools`; `SelectedTool`, `ToolPanel` (the object `CreatePanel` returned, or null), `FocusedToolDescription`; a tool with `NeedsScan` is not selectable until `State == Done`, and its `Description` explains that.

- [ ] **Step 1: Write the failing tests.** Catalog: every entry in `AnalyzerToolCatalog.All` has a non-blank id, title, description and icon data, and ids are unique (passes on the empty catalog). View model, with two fake tools (one needing a scan): selecting the tool that needs no scan builds its panel with a context whose `Log` is the activity log; selecting the scan-needing tool before `Done` does nothing and sets a plain message; after `Done` it builds the panel with `ScanRoot` set; a `CreatePanel` that throws leaves `ToolPanel` null, logs the failure and does not crash; a tool writing to `Context.Log` shows up in `Log.Lines`; leaving the screen cancels the context's token. Screen reader: every tool button in the loaded view has a name and help text, and the description caption exists on the page.
- [ ] **Step 2: Run them and confirm they fail.**
- [ ] **Step 3: Implement the types and the view-model members.** In the view, add the tool strip below the search bar as a wrapping `ItemsControl` of icon buttons (each: icon path, title underneath, `AutomationProperties.Name` and `HelpText` from the tool), a one-line caption bound to `FocusedToolDescription` that updates on mouse over and keyboard focus, and bind the right column to `ToolPanel` with a heading showing the tool title and description. Tool panels are shown through `DataTemplate`s the tool's author registers, so no screen code changes per tool. Clicking a result calls `Context.Select`, which sets the tree's selected item.
- [ ] **Step 4: Run the tests and confirm they pass.**
- [ ] **Step 5: Checkpoint.** Whole suite passes.

### Task 9: Search and duplicate finder (ported, not yet shown)

**Files:**
- Create: `RoninVitals/Analyzer/Engine/DiskAnalysis.cs`, `RoninVitals/Analyzer/Engine/DuplicateFinder.cs`, `RoninVitals/Analyzer/Engine/SearchEngine.cs`, `RoninVitals/Analyzer/Engine/SearchResult.cs`
- Test: `RoninVitals.Tests/Analyzer/DiskAnalysisTests.cs`, `RoninVitals.Tests/Analyzer/DuplicateFinderTests.cs`

**Interfaces:**
- Produces: `DiskAnalysis.ExtensionBreakdown(DiskNode) -> List<ExtensionStat>`, `.FindEmptyFolders(DiskNode) -> List<DiskNode>`, `.EnumerateFiles(DiskNode) -> IEnumerable<DiskNode>`; `DuplicateFinder.GroupBySizeCandidates` and `FindDuplicatesAsync(DiskNode, IProgress<string>?, CancellationToken)`; `SearchEngine.SearchAsync(string query, IProgress<string>?, CancellationToken)`.

- [ ] **Step 1: Port Disk Manager's `AnalysisTests`** (read `RoninDiskManager.Tests/AnalysisTests.cs`) to the new names, and add `DuplicateFinderTests`: two identical temp files and one different file of the same size give one group with `WastedBytes` equal to one file's size; a cancelled token throws; an unreadable file is skipped.
- [ ] **Step 2: Run them and confirm they fail.**
- [ ] **Step 3: Copy the four files,** renamed to the standards, with `ExtensionStat` and `DuplicateGroup` as they are. Nothing in the screen uses them yet; they exist for tools. `SearchEngine` keeps its fixed-drive scope.
- [ ] **Step 4: Run the tests and confirm they pass.**
- [ ] **Step 5: Checkpoint.** Whole suite passes.

### Task 10: More views on the left (largest files, file types, treemap)

This task is started only after the owner has seen the Task 7 and 8 screen and agreed how the views should look, because the look is theirs to decide. Plan it as three small deliverables, each with its own failing tests first.

**Files:**
- Create: `RoninVitals/Analyzer/TreemapLayout.cs`, `RoninVitals/ViewModels/AnalyzerViewSwitch.cs`, plus a view per entry under `RoninVitals/Views/`
- Test: `RoninVitals.Tests/Analyzer/TreemapLayoutTests.cs`, `RoninVitals.Tests/AnalyzerViewSwitchTests.cs`

**Interfaces:**
- Produces: `static class TreemapLayout { static IReadOnlyList<TreemapTile> Compute(DiskNode root, double width, double height) }` with `record TreemapTile(DiskNode Node, double X, double Y, double Width, double Height)`, extracted from `TreemapControl.ComputeLayout` and `Squarify` in Disk Manager's `Controls/TreemapControl.xaml.cs`; an `AnalyzerView` record (`Id`, `Title`, `Description`, `CreateView`) and a switcher on the view model like the tool strip.

- [ ] **Step 1: Write the failing layout tests:** tile areas sum to the bounds' area within a small tolerance; no two tiles overlap; a zero-size node produces no tile; tiles are ordered largest first; an empty root gives an empty list.
- [ ] **Step 2: Extract the layout as a pure class** (no WPF types; `Rect` becomes the record above) and run its tests.
- [ ] **Step 3: Add the switcher and the largest-files and file-types views** (a ranked list each, using `DiskAnalysis`), with tests for the view-model switching and for each list's ordering and counts.
- [ ] **Step 4: Add the treemap view with its ranked list beside it.** The picture is decorative to assistive tools (it has no name) and the list holds the same items and their sizes.
- [ ] **Step 5: Checkpoint.** Whole suite passes.

### Task 11: Accessibility pass, manual checks and docs

**Files:**
- Modify: `RoninVitals.Tests/ScreenReaderTests.cs`, `README.md`

- [ ] **Step 1: Re-read the screen against the Accessibility section of the spec** and add any missing test: focus moves to the headline on open; focus stays on Scan after a scan; choosing a tool moves focus to the top of its panel; splitters are focusable; the log is a named list and not a live region.
- [ ] **Step 2: Manual checks, read-only, only when the owner asks for a live pass:** scan the largest NTFS drive, with the gated test from Task 5 first (`ANALYZER_MEASURE_ROOT`), recording time and peak memory in the output; then the same from the 32-bit build through the screen. Scan a USB or exFAT drive, a mapped network share and a typed folder. Cancel in the middle of each. Check the screen at 860 by 620.
- [ ] **Step 3: Decide the 32-bit policy from the numbers.** If the 32-bit build runs out of memory or its peak working set passes 1.2 GB on a real drive, add a `ScanPolicy` rule (pure, with tests) that sends large NTFS drives to the directory walker on the 32-bit build and logs why; otherwise write "no limit needed" with the measured numbers in the design doc.
- [ ] **Step 4: Update the README** with the Analyzer under features, the vault note's Ronin Vitals page (no em-dashes, bump "Last reviewed"), and the private checklist with what is done and what is untested (screen reader, large drive, 32-bit).
- [ ] **Step 5: Checkpoint.** Whole suite passes, build has 0 warnings, and the owner is told what was and was not checked.

---

## Self-review

- **Spec coverage:** search bar and drive list (Tasks 3, 6, 7); user folder shortcuts (6); scan, cancel, states, leave behavior (6); tree (6, 7); tools strip, caption, right panel, context and catalog (8); activity panel with cap, copy, collapse (6, 7); engine port with trimmed scope and renames (1, 2, 4, 5, 9); path rules (3); manifest long paths (4); accessibility (7, 8, 11); memory risks and 32-bit policy (5, 11); more views and treemap list (10); tests and docs (every task, 11). The spec's "no tools chosen" is honored: the catalog is empty.
- **Names checked across tasks:** `ScanProgress`, `AnalyzerTarget`, `AnalyzerPathResult`, `IAnalyzerScanner`, `ScanOutcome`, `IAnalyzerLog`, `ActivityLog`, `AnalyzerTool`, `AnalyzerContext` and `AnalyzerToolCatalog` are defined once and used with the same signatures later.
- **Left to the implementer:** exact colors and spacing from existing tokens, the icon path for the Home tile, internal helper names, and the exact wording of plain messages beyond the examples given.
