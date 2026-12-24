# Ronin Vitals: Analyzer screen

Dec 13, 2026 · Status: design, waiting for approval. Nothing is built.

## Summary

A new **Analyzer** screen in Ronin Vitals. The user picks a drive or types a folder path, scans it, and sees where the space went. The scan results appear on the left as a tree, and later as a treemap and other views. Tools sit in a strip beside the search bar. Choosing a tool opens its options and actions on the right. A read-only output panel along the bottom shows what the Analyzer is doing behind the scenes.

The scanning code comes from the owner's Ronin Disk Manager (copied and trimmed, not shared). The look is new and built from Vitals' own styles. Disk Manager's visuals are not reused.

This doc settles the screen, the place where tools live, the engine port and the rules it must follow. It does not choose the tools. Choosing them is a later step, and the screen is built so adding one is a small change.

## Why

Vitals tells a user that a drive is nearly full. It does not show what is filling it. Disk Manager answers that, but it is a separate 150 MB download that looks nothing like Vitals. Putting the answer inside Vitals lets the same person go from "Drive C: is 87% full" to "your Downloads folder is 40 GB" without leaving the app.

It also helps the paused history work. A full scan finishes in seconds on NTFS, so a "biggest folders" snapshot would no longer hit the file budget and be marked partial on large drives. The scan result is kept as a plain model so history can use it later. This build does not write any history.

## Goals and non-goals

**Goals**

- Scan a whole drive or one typed folder, show progress, and let the user cancel.
- Show the result as a navigable tree, with room for more views (treemap, largest files, file types) on the same left side.
- A strip of tools, each a title, an icon and a description, and a right-hand panel for the selected tool's options and actions.
- A read-only output panel that logs the scan and every tool action, including the exact command when a tool runs one.
- Work with a keyboard and a screen reader (see Accessibility).
- Reuse Disk Manager's engine without taking its UI.

**Non-goals for this build**

- No file operations. No move, copy, delete or cleanup. Those may arrive later as tools, and any removal then goes through the existing safe-fix tiers, to the Recycle Bin only.
- No choice of tools. The build ships the slot and, at most, one example tool.
- No Disk Manager visuals, theme or window layout.
- No typing into the output panel. It is output only.
- No history writing, no scheduled scans, no network or upload of scan data.

**Anti-goals**

- The scan must not crash the app or exhaust memory on a large drive.
- The screen must not change anything on the PC, not even by accident through a tool that is not finished.
- The tool slot must not need the screen's code to change when a tool is added.

## Constraints

- WPF on .NET 8, MVVM with CommunityToolkit.Mvvm, the same as the rest of the app. No new NuGet package.
- The app already runs as administrator (the manifest requests it). The NTFS fast scan needs that. Keep `requireAdministrator`.
- Both the 64-bit and the 32-bit builds are published. The 32-bit build has a smaller memory ceiling (see Risks).
- Window minimum size is 860 by 620. The screen must be usable at that size.
- Code standards for the port: short comments, real names (no one- or two-letter names such as `ct` or `ex`), named records over tuples, a pure rules class beside a thin machine-access class.
- Accessibility standard set by the 0.4.2 pass: every control named, headings marked, focus lands somewhere useful, results announced once, no hover-only information.
- Nothing in this screen, its tests or its docs refers to any unreleased or private part of the product.

## Approaches considered

| Approach | What it is | Trade-off |
| --- | --- | --- |
| **A. Copy and trim** (chosen by the owner) | The scanner, search and analysis code is copied into the Vitals project in its own folder and namespace, without file operations | Least work, nothing extra to download, the repo stays self-contained. The two copies may drift, which the owner accepts because they are two different apps |
| B. Shared library | One engine project used by both apps | One source of truth, but a third project, a Disk Manager refactor and more work now. Makes sense later, if Disk Manager moves into Server Manager and the engine must live in two places |
| C. Launch Disk Manager | Vitals starts the other app | No shared code, but a second 150 MB download and no new look inside Vitals, which is the point |

**Choice: A.** The ported folder has no references to Vitals' screens, so moving it into a shared library later is a mechanical job.

## Screen layout

```
 Analyzer                                                          (level 1 heading)
 [ Drive or folder  C:\  v ............ ] [Scan] [Cancel]
 [tool] [tool] [tool] [tool]  ...                       tool strip, wraps on a small window
 One-line description of the focused or hovered tool
 +-----------------------------------+--------------------------------+
 | LEFT: the scan                    | RIGHT: the selected tool       |
 | view switch: Tree | (more later)  | its options, actions, results  |
 | tree, later treemap and others    |                                |
 +-----------------------------------+--------------------------------+
 | Activity (read-only)                                         [Hide]|
 | [Scan] Opening volume \\.\C:  ...                                  |
 +--------------------------------------------------------------------+
```

**Search bar**

- An editable drop-down. It lists the ready local drives (letter, label, size). The user can also type or paste a path.
- It also offers shortcuts to the signed-in person's Downloads, Desktop and Documents, resolved through `UserLocations`, so they point at the right profile when an administrator approved the prompt for someone else.
- A typed path is checked before scanning (see Path rules). A bad path shows a plain message under the box and nothing starts.
- A file path scans nothing. It shows that file's size and date and says that a folder is needed for a scan.

**Tool strip**

- Placement: below the search bar (the owner has not decided). My default is below, because the path box needs the width and the strip can wrap. Changing it later is a layout change only.
- Each tool is an icon button with its title under it. The description appears in one caption line under the strip on hover and on keyboard focus, and again at the top of the tool's panel. It is never in a hover-only tooltip.
- Tools that need a finished scan are disabled until there is one, and say why in their description.

**Left side: views of the scan**

- A view switcher at the top. The first build has the tree. Treemap, largest files and file types are added later as more entries, using the same pattern as the tool strip.
- The tree is a real `TreeView`, virtualized, with children loaded when a branch opens, sorted by size, each row showing name, size and a share-of-parent bar.
- A treemap, when added, must come with a ranked list of the same items, because a picture alone tells a screen reader nothing.

**Right side: the selected tool**

- Empty until a tool is chosen. Then it shows that tool's title and description, its options, its actions and its results list.
- Clicking a result highlights the matching item in the left view.

**Bottom: activity panel**

- Read-only list of lines: scan steps and progress, tool actions, and the exact command for any tool that runs one. No input box. It reuses the existing `ConsoleLine` record and the look of the symptom console list.
- Collapsible behind a "Show" bar like the action log, and collapsed by default on a small window.
- Keeps the last 2,000 lines so a long scan cannot grow it without limit. Has a "Copy" button.
- Not a live region: it is too busy to announce. It is a named list that can be read on demand.

**States**

| State | Left | Right | Notes |
| --- | --- | --- | --- |
| Nothing scanned | "Pick a drive or folder and press Scan." | Tools shown, those needing a scan disabled | |
| Scanning | Progress and a count of items so far | Tools disabled | Cancel works at any time |
| Done | The tree | Tools enabled | Announce "Scanned C: ... items in ... seconds" once |
| Cancelled | Keeps the previous result, or empty | | Say so plainly |
| Failed | A plain message and what to try | | Details in the activity panel |

**Leaving the screen.** Going Home during a scan cancels it without a prompt, because the scan only reads and nothing is lost. A finished scan is not kept after leaving, since it can be large. Opening the Analyzer again starts empty.

## The tool slot

One small record per tool, in a list the screen reads, the same idea as the module cards on Home:

- `Id`, `Title`, `Description`, `IconPathData` (WPF path data, converted from the owner's SVG artwork).
- `NeedsScan` (bool).
- `CreatePanel` (a factory that builds the tool's view model, given an `AnalyzerContext`).

`AnalyzerContext` is what a tool may touch: the scan result (read-only), the current selection (so a tool can highlight in the left view), a way to write lines to the activity panel, and a cancellation token. It gives a tool no way to reach the screen's own controls.

Adding a tool means adding one entry and its panel. The screen's code does not change. A catalog test checks that every tool has a title, a description, an icon and a name for screen readers, in the style of `CatalogCompletenessTests`.

## Engine port

**Copy, trimmed.** Into `RoninVitals/Analyzer/Engine/`, namespace `RoninVitals.Analyzer`:

| Keep | Leave behind |
| --- | --- |
| `ScanEngine` (the filesystem router), `MftScanEngine`, `FallbackScanEngine`, `NativeMethods`, `DiskNode` | `ShellCommandBuilder` (file operations) |
| `DiskAnalysis` (file types, empty folders), `DuplicateFinder`, `SearchEngine` | `RecycleBin`, `CleanupScanner` |
| `FileSystemHelpers` (reparse check, long paths, size formatting) | The treemap control, the tabs, the Windows tools tab, `OperationLog`, `AppSettings` |

The pure squarified layout in `TreemapControl` (the `ComputeLayout` and `Squarify` functions) is logic, not look. It can be extracted into a pure class when the treemap view is built.

**Changes while porting**

- Rename to the code standards (`ct` becomes `cancellationToken`, `ex` becomes `exception`, and so on). Drop the box-drawing comment banners.
- The engine already reports through `Action<string> logConsole`. Keep that as the single feed into the activity panel, and add a structured progress report (items counted, bytes counted) next to it.
- Keep skipping junctions and symlinks so scans cannot loop or double-count. This is read-only, and no file is opened for writing.
- The `DuplicateFinder` and `SearchEngine` come across but are not exposed in the first build. They exist for tools.
- Add `<longPathAware>` to Vitals' `app.manifest` (Disk Manager has it, Vitals does not). Keep `requireAdministrator`.
- Tests come with the port (see Tests).

## Path rules

A small pure rules class, `AnalyzerPathRules`, decides what a typed path means:

- Trim, expand nothing (no environment variables), then `Path.GetFullPath`.
- Reject empty text, device paths (`\\.\` and `\\?\GLOBALROOT`), and anything that does not exist.
- A drive root or a folder is scannable. A file is shown as a file.
- Network shares (UNC and mapped) are allowed and use the directory walker. They may be slow, so the activity panel says which engine was chosen.
- The result is a named record (`AnalyzerTarget`: the full path, kind, and the drive root), not a tuple.

## Accessibility

- Heading level 1 "Analyzer". The tree is a `TreeView` with each row named in full, for example "Downloads, folder, 8.1 GB, 12 percent of the drive".
- Search box, drive list, Scan and Cancel are named. Each tool button has a name and help text, and its description is also on the page, not only in a tooltip.
- Focus: on opening, focus goes to the heading (as other screens do). After a scan finishes, focus stays on Scan and the result is announced once through the existing live-region helper. Choosing a tool moves focus to the top of its panel.
- Splitters between the panels are keyboard-focusable with arrow keys.
- The activity panel is a named list and is not announced.
- Extend the existing screen-reader tests: every button named, headline is a heading, tool catalog complete.

## Risks

1. **Memory on large drives.** The fast scan builds a table of every entry, a path for each, and a node for each. On a drive with several million files this can reach gigabytes. The 64-bit build can usually cope. The 32-bit build cannot. This must be measured on a large real drive before the design is trusted. Options if it is too heavy, in order of preference: trim the engine's per-entry memory, scan the chosen folder only and drop entries outside it early, and for the 32-bit build use the directory walker with a file limit and say so. Do not let it fail with an out-of-memory crash. Catch it, log it and show a plain message.
2. **Scanning a folder still reads the whole volume's table.** On NTFS the fast scan reads the volume and then keeps one branch. It is fast, but the memory risk above applies even to a small folder. Confirm this in the code and decide whether to drop outside entries early.
3. **Small window.** Four regions at 860 by 620 is tight. The activity panel collapses by default and the strip wraps. Check at the minimum size.
4. **Big trees in the UI.** Only the first level and opened branches are built as UI rows. The full tree stays as data.
5. **Scan side effects.** The scan opens the raw volume for reading only. A failure to open it must show a plain message, not a crash.

## Tests

- Engine, against a temporary folder tree: directory walker totals, reparse points skipped, cancellation, long path handling.
- The pure parts: file-type breakdown, empty folders, size formatting, path rules (every kind of typed text), tool catalog completeness.
- View model: state changes (nothing, scanning, done, cancelled, failed), the Scan button stays usable and keeps focus while running (the 0.4.2 lesson), activity panel line cap.
- Accessibility tests added to `ScreenReaderTests`.
- By hand, read-only: an NTFS drive scan of a real large drive (time, memory, 64-bit and 32-bit), a USB or exFAT drive, a mapped network share, a typed folder, Cancel in the middle.

## Build order

Each phase builds, passes `dotnet test` and can be reviewed alone.

1. **Engine port and tests.** The trimmed engine, renamed to the standards, with progress reporting, path rules and tests. No UI.
2. **Analyzer screen.** Home tile, navigation, search bar, drive list, Scan and Cancel, the tree, the activity panel and its states. No tools yet.
3. **Tool slot.** The tool record, context, catalog and strip, the right-hand panel and a placeholder or one simple example tool, plus the completeness test.
4. **More left-hand views.** Treemap (with its ranked list), largest files, file types.
5. **Accessibility pass and manual checks** at the minimum window size and with a screen reader.

Update the README and the vault note when a phase ships.

## Open questions

The engine is the owner's own code, so reusing it needs no licence decision.

Decisions that are still the owner's. The defaults written above stand until changed.

- [ ] **Tool strip placement.** Default is below the search bar. The other option is to its right.
- [ ] **Memory on the 32-bit build.** Default is to measure first, then limit the 32-bit build if needed.
- [ ] **First tool.** None is chosen. The build can ship the slot with one small example tool, or the strip empty with a note.
- [ ] **Treemap in the first release.** Default is no: ship the tree first, add the treemap in phase 4.
- [ ] **Icon artwork.** The owner supplies the SVGs for the tools. Until then a plain placeholder icon is used.
- [ ] **History link.** Whether a finished scan should later feed the history snapshots is for the history work, not this build.

## Left to the builder

Control and template details, exact colours and spacing from the existing style tokens, the progress feed's shape, the number of tree rows built at once, wording of the plain messages, and the names of the internal classes beyond those given here.
