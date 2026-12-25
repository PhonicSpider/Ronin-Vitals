# Ronin Vitals

A Windows diagnostic and repair tool for people who are not technical. Pick what feels wrong ("my internet feels slow", "Wi-Fi keeps dropping"), press one button, and Vitals runs the relevant checks, explains each result in plain language, and tells you what to do about it: a fix you can do yourself, a fix Vitals can apply for you, or a clear "this needs a technician / your ISP / your IT department".

A **Tech Mode** switch reveals the same results the way a technician wants to see them: the exact command behind each check and the raw numbers, plus a live PowerShell console.

> **Status: early and under active development.** Every symptom card now runs real checks, with guidance for each result. See [What works today](#what-works-today) for what was verified how.

![Home screen](docs/screenshots/home.png)

## Download and updates

Get it from the [Releases page](https://github.com/PhonicSpider/Ronin-Vitals/releases). It runs on 64-bit Windows 10 and 11, and there are `win-x86` files for a PC that runs 32-bit Windows 10. No .NET is needed. Checks need Windows 10 version 1607 or later and Windows PowerShell 5.1 (part of Windows 10 and 11) or PowerShell 7; if PowerShell is blocked or broken, the checks that use it say **Not checked** and why, and the rest still run. There are three downloads:

- **Installer** (`RoninVitals-<version>-win-x64-setup.exe`). Installs to Program Files or any folder you pick, always in its own `Ronin Vitals` folder. Its **Portable copy** choice keeps the app's data in that folder and adds no shortcuts and nothing to uninstall, for running from a USB drive.
- **Portable zip** (`RoninVitals-<version>-win-x64-portable.zip`). The same portable copy, unzipped by hand.
- **Single file** (`RoninVitals-<version>-win-x64.zip`). One self-contained `RoninVitals.exe` to run from anywhere. Older versions update through this file. It offers to move to an installed copy when a newer release is out.

The report preview uses the Microsoft Edge WebView2 runtime, which Windows 11 includes. Releases from 0.3.1 on are code-signed, so Windows shows the publisher name on the administrator prompt. SmartScreen may still warn about a new download for a while, because it builds trust from download history. Each release also carries `.sha256` files if you want to check a download.

### Going back to an older version

Run that version's installer. It warns you, backs up your settings and history first, then installs it. A copy that is older than the version installed there for any other reason is not started.

### Checked on every start

In an installed or portable copy, the `RoninVitals.exe` at the top of the folder checks every file the version shipped before it starts the app, and holds them open so they can't be swapped. If one is missing or changed, the app is not started. **Repair** downloads the same version again and puts the files back; without an internet connection it says so and the app stays closed. **Check and repair files**, under Settings (the gear at the bottom left of Home), runs the same check whenever you like. A single-file copy has no separate files to check.

When it starts, Vitals asks GitHub whether a newer release exists. If the check is quick and you are up to date, you see nothing. If it takes a moment, or there is an update, a small loading screen appears. An update is only downloaded after you press **Update now**; it is checked against the release's SHA-256, and its digital signature must come from the same publisher as the copy you are running, before it is used. An installed copy updates with the installer and opens the new version only when the installer reports success; if it fails or is cancelled, the old files are put back, a message says where the log is and the old version opens again. A single-file copy swaps its own file and puts the old one back if the new one fails the check. When a single-file copy moves to an installed one, the old file is replaced by a shortcut only after the move has worked. The update log is `%LocalAppData%\RoninVitals\update.log`, or `Data\update.log` in a portable copy. **Not now** starts the current version as it is. Start the app with `--skip-update-check` to skip the check, or set the environment variable `RONINVITALS_SKIP_UPDATE_CHECK` to `1` on a PC (or push it to many PCs from a management tool) to turn it off for good.

The first time a version runs (after an update, and on a fresh install), Vitals shows a **What's new** window with the same notes as that version's release on GitHub, once per version. The start-up update check usually has those notes already, so nothing more is requested; if it doesn't (for example after pressing **Not now** on a newer update), Vitals asks GitHub for that version's release notes. With the update check switched off as above, nothing is requested and no window appears. If GitHub can't be reached, no window appears and Vitals tries again next start; once GitHub has answered, the version is not shown again. Only links to github.com open from the notes, and they open in your own browser, not as administrator.

## Documents

The book button at the bottom left of Home opens a window of how-to pages that teach you to do by hand what Vitals checks: errors and crashes, logs, devices and drivers, drives, network, speed and battery, Windows updates and repair, sound and printers, and security. Each page starts with the Windows menu or app, and gives commands, explained part by part, where they are the only way or a useful second one. Each how-to has a worked example, with made-up values, showing how to read the result. The pages are built into the program and need no internet. Screenshots are from Windows 11. Beside the button are the version number and Settings.

## Widget mode

The third button at the bottom left of Home swaps the full window for a small one that stays on top of other programs. It shows uptime, network, CPU, RAM and GPU use, and how full each drive is. A reading that can't be taken says why. The pin button moves it to the next corner of the screen, you can also drag it by its title, and it remembers where you left it. While it is open, Vitals also has an icon beside the clock: right-click it to go back to the full window or to close Vitals. The arrows button on the widget goes back too. Opening it gives up any administrator rights the helper holds.

## Administrator rights

Ronin Vitals runs as you. When something needs administrator rights, Windows asks, and a separate helper does only that job from a fixed list: it takes no commands or file paths. One approval lasts until you close the app, open widget mode, lock the screen or sign out, and "Admin rights on" with a **Turn off** button shows while it lasts. Buttons that will bring up the prompt carry the Windows shield. Settings needs approval to open. Under Settings you can choose **Start as administrator**, or open a separate PowerShell window with administrator rights; the console inside Vitals runs as you.

## How it works

You choose an area, then a symptom. Each symptom is a card with a short list of checks.

![Picking a symptom in the Network area](docs/screenshots/network-symptoms.png)

Opening a card shows a short "Gathering information" step, then the checklist. Press **Run diagnostic** and the checks run one at a time. Each ends as pass, warning, problem or not checked, with a one-line explanation. A warning or problem has a button underneath that either explains what to do or, where it is safe, does it for you.

![A finished diagnostic with guidance open](docs/screenshots/wifi-card-guidance.png)

In the screenshot above this PC's Wi-Fi is disconnected (it is on Ethernet), so the signal and interference checks say so instead of pretending to measure something. The power-saving check found a real setting worth changing, and offers a button for it.

### Tech Mode

Flip **Tech Mode** on and the checklist slides left while a **Technician Console** opens beside it. For every check it shows the command behind the result (or the closest PowerShell equivalent, for checks that call .NET or WMI directly) and the raw reading, instead of the friendly sentence. The box underneath is a real PowerShell session you can type into.

![Tech Mode with the Technician Console open](docs/screenshots/tech-mode-console.png)

The checklist on the left stays exactly as a normal user would see it. Tech Mode only adds, it never changes what the regular view says.

### Security checks

A tile in the tools grid under the four areas on the home screen opens a security screen with five options: scan with **Microsoft Defender**, run **Vitals' own file check**, **check open ports and scheduled tasks**, **check Windows' built-in protections** (Windows Firewall, administrator prompts and Remote Desktop), or **run every check**.

![The four security check options](docs/screenshots/scan-options.png)

- **Microsoft Defender** starts by naming the antivirus that protects this PC, whichever one it is (Windows keeps a list of them, and Vitals shows each one's status, whether its virus definitions are current, who made it and where it lives). It warns if nothing is on, if the one that is on has old definitions, or if two are on at once. Then it checks that Defender is on, that its virus definitions are current (with a one-click "update now"), and runs its quick scan. Vitals drives Defender rather than pretending to be an antivirus. If you use another antivirus such as ESET, Norton or McAfee, Windows keeps Defender off on purpose, and Vitals says so and points you to that program instead of raising a false alarm.
- **Vitals' own file check** looks for things worth a second look: programs disguised as documents (`invoice.pdf.exe`, or names that use a hidden right-to-left character), recent unsigned programs in Downloads, Desktop and Temp, and startup entries that launch from Temp or Downloads. It reports "worth a look", never "this is malware", because it cannot tell the difference.

- **Open ports and scheduled tasks.** The port check lists every program that is listening for connections, other than Windows itself: its name, what it says it is (or "No description published"), who made it, where it lives, whether its digital signature is valid, and which ports are open to your network and which only to this PC. It warns only for a program that other devices can reach and that has no verified signature or runs from an odd folder, so a signed game launcher does not raise an alarm. The task check reads every task in Windows' Task Scheduler and lists the ones set to run by themselves, with each task's description, what it runs, when it starts, its start and end times if it sets them, when it last ran and next will, which account it runs as, and when Windows stops it. It flags only a task that starts a program from Temp or Downloads, runs an encoded PowerShell command, or hides a download.

**Report.** When the checks on any card finish, the report opens by itself in a window inside the app, so you can read the findings first and close it to use the fix buttons on the card. **Show report** at the top of the card, above the checks, opens it again; it appears only after a run and goes away when you leave the card, so it never shows an old report. The window is in the same spirit as the report Windows makes for the battery. Nothing is saved at that point. It shows a summary, a one-line result for every check, then each check in full with what to do about it, the complete lists of ports and tasks, and the technical detail behind each result. **Go back** closes the window and the report is gone; **Save this Report** opens a Save dialog with `Documents\Ronin Vitals\Reports` and a dated name already filled in, and writes the same page as one HTML file you can open in any browser. The page has no script and loads nothing from the internet, in the app's own colours and fonts, and the window inside the app can't follow links or download anything. It includes your computer name and program locations, so look it over before sharing it. The window uses Microsoft Edge WebView2, which comes with Windows 11 and current Windows 10; if it is missing, the report can still be saved and opened in your browser.

![The report window, showing the one-line result for every check](docs/screenshots/report.png)

None of this deletes, moves, disables or closes anything. Defender handles what it is sure about by its own normal policy.

![Run every check with Tech Mode on, on a PC that uses ESET](docs/screenshots/security-checks-run-every-check.png)

### Debloat Windows

A card below Security checks lists things many people don't want: preinstalled apps and games, Copilot and other AI features, data sent to Microsoft, ads and suggestions, location, and a few things that run in the background. Each line says what it is, what you would lose, and where it stands on this PC right now (installed or not, on or off). Anything already removed or switched off is shown that way and can't be ticked again.

Nothing is ticked for you. You tick what you want, look over the list, then confirm. Vitals makes one System Restore point, makes the changes and writes each one to the action log. A switched-off setting has a **Turn back on** button. A removed app has a **Get from Store** button; apps are removed for your account only, and a restore point does not bring them back. Some switches are Windows policies, so the Settings app may say they are managed by your organization.

![The Debloat screen, with each app marked installed or not installed](docs/screenshots/debloat.png)

It deliberately leaves Windows Update, Microsoft Defender, Windows services, Edge itself and the Store alone.

### Analyzer

A card on Home opens the Analyzer, which shows what is taking up the space on a drive or in a folder. Pick a drive from the list, or type the full path of a folder, and press Scan. The list also offers the Downloads, Desktop and Documents folders of the person who is signed in. The results appear as a tree with the biggest items first, each with its size and its share of the folder above it.

Sizes are the space files take on this PC, so a file kept online only, or compressed, does not count at its full length. Tools on the right work on the finished scan: the largest files, the folders with the most files, big files left unchanged for years, space by file type, a Clean-up tab (where Windows keeps space, old installers and archives in Downloads, and virtual disks, mail files, game libraries and node_modules folders), duplicates, coverage (what the scan could not read or did not follow), and an export to text, spreadsheet or web page. A Programs tab lists installed programs by the size their installers reported and needs no scan. The Treemap button shows the results as boxes sized by space instead of a tree. Restore point sizes come from Windows, because the scan can't read them.

On an NTFS drive the scan reads the drive's file table, which takes seconds even on a large drive. On any other drive, or if that fails, it walks the folders instead, and the log says which it used. Cancel stops a scan, and leaving the screen cancels it too. The Analyzer only reads: it never deletes, moves or changes anything.

A row of icon buttons under the search box acts on what is picked in the results or on the tree itself: copy the path, show it in Explorer, sort by name instead of size, show only the empty folders (and the folders above them), close every open folder, and jump to the duplicates tab. Tabs above the right-hand panel open the tools that have choices of their own, and they stack into extra rows when the pane is narrow:

- **Largest files** lists the biggest files in the scan, 10 to 250 of them.
- **Old and unused** lists big files that have not been written to for a year or more. Windows does not record when a file was last opened, so it goes by the last time each file was written to.
- **File types** adds up the files by extension, with each type's share of the space.
- **Windows space** shows how much of the usual space hogs (hibernation file, page file, old Windows copy, update downloads, component store, temp folders, crash dumps and others) are in the scan, with a plain explanation and advice for each.
- **Duplicates** finds files with exactly the same contents, hashing only files that share a size. Nothing starts until you press Find duplicates, and Stop ends it. Files that live in the cloud and are not stored on the PC (OneDrive on-demand files, for example) are skipped so nothing gets downloaded, and paths that are hard links to one file are counted as one copy.
- **Export** saves a text report or a spreadsheet file of the biggest files, to a place you pick.

A tool that needs a scan is dimmed until one has finished, and its help text says so. Everything is still read-only: the only thing the Analyzer ever writes is the export file you choose to save.

A log at the bottom lists what the scan and the tools are doing, for anyone who wants to see behind the scenes. It is read-only, can be copied and can be hidden.

## What works today

Four areas and 21 symptom cards: **Network**, **Hardware**, **Software**, **System**. Every check on every card looks at your PC for real; nothing shows a made-up result. Every card makes a report when its checks finish, and so does the separate **Security checks** screen. The slow-computer report lists the programs that start with Windows (on and off), the programs using the most processor and memory, each drive and what kind it is, and the free space on each; the heat report adds the temperature sensors Windows shares, the graphics card's temperature, fan and load, each drive's temperature, the times the PC shut off without warning, and what hardware the PC has to keep cool; the four Network reports list every network adapter with its address, router and DNS servers (private addresses only), the ping results, the Wi-Fi networks nearby by channel (never by name), the Wi-Fi disconnects of the past week with the reason for each, the network drivers, the sites tried and the hosts-file, firewall and proxy findings; the Software and System reports list the programs that crashed or froze with the file that failed and what Windows' error code means, the runtime libraries installed, every blue screen with its stop code explained, how often Windows started over the past month, the services and drivers that failed to start, the memory Windows has promised out and the memory its drivers hold, the programs holding the most handles, the settings that pause or block Windows Update, whether Microsoft's update servers answer, when updates were last checked and installed, the Windows version and the month it stops getting security updates, activation, whether a company or school manages the PC, clean-up and tweak tools that change settings, the health of the built-in apps behind Settings and Start, the policy settings in force, and the errors in the System log grouped by who reported them. The drive report adds every drive with its letters, type, connection and size; what the drives say about themselves (failure warning, damaged and unreadable sectors, cable errors, age, temperature); the drive errors and drive-related blue screens Windows logged; and the disk-check flag on each drive. The check-everything report starts with what the PC is made of (processor, memory, graphics card, motherboard and the age of its BIOS) and adds the memory sticks and their speed, the results of Windows' own memory test, hardware errors Windows logged, graphics driver restarts, devices that show a warning in Device Manager and the battery's wear on a laptop. In the lists of busy programs, well-known Windows programs such as Defender, Windows Update and search indexing are explained in plain words. The Defender scan was verified on a PC that uses ESET, where it correctly steps aside; the path where Defender itself is the active antivirus has been tested only in unit tests so far. The Debloat screen's reading of what is installed and switched on has been run on a real PC; removing apps and changing settings has so far been tested only in unit tests. The Analyzer's scan has been run on real drives and the screen has been used by hand; it has not yet been tried with a screen reader.

| Card | Checks |
| --- | --- |
| Network: My internet feels slow | 15: how the PC is connected, download and upload speed, router and internet response time, packet loss, slowdown under load, Wi-Fi crowding, signal, band and speed, DNS speed, cable link speed, damaged packets, network driver, VPN, proxy |
| Network: I can't get online at all | 16: how the PC is connected, adapter status, network driver, Wi-Fi switch and Airplane mode, address assignment and how it was set up, address clashes, router, internet beyond the router, DNS (and against a public one), what Windows thinks of the connection, sign-in page, VPN, proxy, Windows networking services |
| Network: Wi-Fi keeps dropping | 13: how the PC is connected, Wi-Fi switch, signal, band and speed, security, interference, disconnect history, stability, Wi-Fi driver, power saving (plan and adapter), address clashes, Windows Wi-Fi services |
| Network: A website or game won't load | 10: popular sites and game services, DNS against a public one, clock, proxy, VPN, IPv6, packet size, hosts file, firewall rules, browser data |
| Hardware: My computer feels slow | 11: CPU, memory, disk activity, startup programs, type of drive Windows is on, two antivirus programs, fragmentation, free space, power plan, CPU slowdowns, time since a full restart |
| Hardware: Fans are loud or it's overheating | 9: temperature, graphics card, drive temperatures, CPU slowdowns, sudden shutdowns, fans, CPU load, busiest program, power plan |
| Hardware: A drive might be failing | 7: Windows' health verdict, the drives' own failure warning, wear and temperature, read/write errors, drive-related crashes, disk-check flag, free space |
| Hardware: Games stutter or run slowly | 13: CPU load, busiest programs, memory, graphics card, temperature, CPU slowdowns, power plan, screen refresh rate, graphics driver, graphics driver restarts, disk activity, connection stability, free space |
| Hardware: The PC freezes or restarts on its own | 11: shutdowns and blue screens, drive-related crashes, hardware errors, memory test, temperature, CPU slowdowns, drive health, drive errors, graphics driver restarts, devices with problems, pending restart |
| Hardware: There's no sound | 4: the output Windows is using and its volume or mute, sound services, devices with problems, pending restart |
| Hardware: My printer won't print | 5: printers and the default one, stuck print jobs (document names are never read), print service, devices with problems, pending restart |
| Hardware: A USB or Bluetooth device isn't working | 5: devices with problems, Bluetooth adapter, Bluetooth service, USB power saving, pending restart |
| Hardware: The screen flickers or looks wrong | 6: refresh rate, graphics driver, graphics driver restarts, graphics card, devices with problems, pending restart |
| Hardware: Won't sleep, or wakes by itself | 4: what is keeping the PC awake, which devices can wake it, what has woken it, pending restart |
| Hardware: Not sure - check everything | 19: what the PC is made of, CPU, memory and its sticks, memory test, hardware errors, temperature, CPU slowdowns, graphics card and its restarts, fans, drive health, wear and errors, free space, shutdowns, devices with problems, battery |
| Software: A program keeps crashing | 11: programs that crashed or froze (with the error code explained), Windows' own desktop and Settings programs, runtime libraries, graphics driver restarts, hardware errors, memory test, memory use, memory promised out, free space, Windows' repair store, waiting updates |
| Software: Computer won't start up properly | 14: start-up time and slowdowns, how often Windows started, unexpected shutdowns and blue screens (stop codes explained), services and drivers that failed, start-up mode (Safe Mode, Fast Startup), Startup Repair history, pending restart, recovery tools, disk-check flag, drive errors, drive health, devices with problems, room on the Windows drive, start-up programs |
| Software: Something's using too much CPU or RAM | 11: CPU load, busiest programs, overall memory, biggest memory users, memory promised out and drivers' memory, handle leaks, frozen programs, two antivirus programs, disk activity, start-up programs, time since a full restart |
| System: Windows won't update | 12: update services, settings that pause or block updates, update servers reachable, clock, room on the Windows drive, stuck update files, Windows' repair store, pending restart, failed updates (with the error explained), when updates were last installed, waiting updates, whether this Windows version is still supported |
| System: Settings keep resetting or acting weird | 11: system file scan, Windows' repair store, built-in apps behind Settings and Start, desktop and Settings crashes, user profile, settings locked by policy, managed by a company or school, tweak tools, activation, pending restart, room on the Windows drive |
| System: General health check | 17: Windows version support, activation, system files, update services, last update, waiting updates, pending restart, time since a full restart, recent errors, shutdowns and blue screens, crashes, failed services, hardware errors, drive health, drive errors, devices with problems, antivirus, room on the Windows drive |

A few things worth knowing about what the checks can and cannot see:

- **Temperature is a motherboard sensor, not the CPU core.** Reading the real CPU temperature needs a kernel driver, which is a bigger trust decision than this project has made so far. The check says so in its result, and the throttling check (Windows' own record of the CPU being slowed down) is the better signal.
- **Windows can't read fan speed** on most PCs. The fan check reports what Windows lists, says what it cannot see, and the fix button explains how to check fans by ear and clean them.
- **Some checks need administrator rights:** the system file scan, Windows' repair store check, the start-up timing log, the disk-check flag, drive wear and failure warnings, fragmentation and what keeps the PC awake. Windows asks the first time one is run. If you decline, those checks say so instead of guessing. The scan, repair-store, disk-flag and wear checks have so far been verified with sample tool output in unit tests; the other checks have also been run against a real PC. The port check works without administrator rights, but then Windows hides where a few of its own programs live, so those can show "Couldn't be read" and be highlighted; with **Start as administrator** on they resolve.
- **Most fix buttons explain what to do rather than doing it.** A button only changes something when the change is small and safe (see Safety below). Repairs such as clearing the Windows Update cache or running DISM are explained step by step instead, because Vitals cannot undo them.

Vitals does not check for or install driver updates yet. Device Manager or your PC maker's support page is the place for that.

Some things the checks do that go beyond a simple "is it on":

- Tell **why** there is no connection (adapter disabled, cable unplugged, or no adapter at all).
- Tell **which side of your router** a problem is on, with ping tests to the router and to the internet.
- Read the Windows Wi-Fi event log for real disconnects instead of guessing, and tell a real drop from a disconnect you chose, one Windows made when a cable took over, or one the Wi-Fi driver made. Windows' virtual Wi-Fi Direct adapter is left out because it isn't the connection you use.
- Read the Wi-Fi link itself: band (2.4, 5 or 6 GHz), channel, standard, speed to the router, and how it is secured. It notices when your router also offers a faster band than the one you are on.
- Say so when Windows is hiding the nearby Wi-Fi networks (the Location setting) instead of reporting "no interference".
- Notice when you are on Ethernet: Wi-Fi checks that do not apply say so, and a Wi-Fi setting worth changing is mentioned without raising a warning.
- Find the biggest packet that reaches the internet whole, test upload speed, and measure how much the reply time swings, since those explain calls and games that stutter on a connection that "tests fine".
- Measure whether your connection falls apart under load (bufferbloat) with a short background download.
- Answer "is it me or them?" for a site that won't load: try about ten popular sites and game services at once (Steam, Epic, Xbox, Discord and others), compare your DNS against a public one, spot a "sign in to this Wi-Fi" page, and check the system clock, the proxy, the hosts file and firewall rules for something quietly blocking just some sites.

## Safety

This tool is meant to be safe to run on a machine you care about.

- **Checks only read.** Registry reads, WMI queries, event log reads, pings and DNS lookups. They do not change settings.
- **Fixes are few, small and reversible.** Today: flush the DNS cache, renew the IP address, clear temporary files (only ones untouched for a day, so a running installer keeps its files), update Microsoft Defender's virus definitions, re-sync the system clock, clear browser caches (never passwords, cookies or history, and only when the browser is closed), and turn off Wi-Fi power saving. The last one remembers your previous values and has an **Undo** button. The [Debloat screen](#debloat-windows) changes more, and only what you tick.
- **Fixes go through one gate.** Each fix has a safety tier. A fix marked as needing confirmation needs a System Restore point from the last day (it makes one, or uses a recent one and tells you before you approve) and refuses to run if it cannot. Vitals checks that Windows really made the point, because Windows can answer "done" and skip it. Windows makes at most one new restore point a day, so when it will skip one because another was made recently, Vitals says so before you approve (on the Debloat review screen and under the checkpoint button on Home): how long ago the last point was made and when the next can be made. If you go ahead, the log says the change relies on that earlier point. Restoring a restore point never touches your own files, but it does undo programs, drivers and Windows updates installed since. The Debloat screen goes through this gate, with one restore point for everything you confirm together. None of the fix buttons on the symptom cards needs one.
- **What it sends over the internet.** Nothing from your files or settings is uploaded. Vitals starts with one request to GitHub's releases page for this project, carrying the app name and version, to look for a newer version. The network checks you choose to run also reach out, because that is what they test: the speed test downloads from and uploads test data to Cloudflare, and the reachability and speed checks contact well-known sites (including Cloudflare's 1.1.1.1 for ping and DNS tests, and neverssl.com), Microsoft's connection-test page and Windows Update's servers. A check that doesn't touch the network never does.
- **Windows tools run from the system folder.** The programs Vitals starts (netsh, powercfg, sfc, PowerShell and so on) are always taken from the Windows system folder, never from whatever sits beside the app, because some of them run as administrator. Windows libraries the app loads by name are likewise taken from the system folder.
- **A check that couldn't run, or could only read part of what it needed, says so.** If Vitals can't read what a check needs, the result is **Not checked**, in grey with a question mark. It is never shown as a pass, it has no fix button, and a report that contains one is not called an all-clear. A check that finds a real problem still shows the problem even if a sibling check could not run.
- **Leaving a card stops its scan.** A long check such as the system file scan is ended when you leave the card, so it does not keep running in the background.
- **Tech Mode console has a Stop button.** A command that never returns (`ping -t`, a prompt waiting for input) can be ended. Stopping resets the shell, so variables from earlier commands are cleared.
- **Keyboard and screen readers.** Buttons show a focus ring when you tab to them, the Tech Mode switch, check status icons and vitals tiles have spoken names, and text meets a 4.5:1 contrast (a disabled button is dimmed). The window shrinks to fit a small or highly scaled screen.
- **Reports show full details.** Reports include what a task or startup entry runs, in full, and folder paths as they are, because a technician needs them to diagnose a problem. If a command line contains a password or key, it appears in the report, so look a report over before sharing it outside your own company.
- **It runs from any folder.** Install it into its own folder. Add-ons go in the `Plugins` folder of an installed or portable copy (beside the app for the single file). An add-on and an update are accepted only when signed by the same publisher as the running program; an unsigned add-on is skipped and Home says so. The few Microsoft libraries .NET unpacks into the account's temp folder are checked on every start: each must carry a Microsoft signature, and each is held open so it can't be swapped afterwards. If one has been changed, Vitals says so and doesn't start.
- **Running as a different administrator.** If you approve the administrator prompt with another admin login, the helper runs as that admin while Vitals stays yours. With **Start as administrator** on, Windows runs all of Vitals as that admin. Vitals still reads the person who is signed in: their Downloads, Desktop, Documents and temp folders, browser caches, startup items, installed programs and settings come from their own profile and registry, and Debloat changes their settings and Store apps (through Windows' own per-user option), not the administrator's. If Windows won't say who is signed in, or their profile can't be found, those checks say **Not checked**, the temp and browser-cache fixes decline, and Debloat locks its per-user items.
- **Windows in another language.** Vitals reads some of Windows' command-line tools in English (the system file scan, the disk-check flag, the Wi-Fi and proxy reports and a few more). On a PC set to another display language those checks say **Not checked** instead of guessing.
- **A crash leaves a note.** If something unexpected stops the app, a report is saved to `%LocalAppData%\Ronin Vitals\Crash reports`, or `Data\Crash reports` in a portable copy (the last ten are kept), and a message says where. Nothing is sent anywhere.
- **Applied fixes are logged.** Each change appears in an on-screen action log in plain language. A fix that can be reversed has an **Undo** button for 15 minutes, and the button goes away when that time is up. The log is also saved on the PC, in `C:\ProgramData\Ronin Vitals\action-log.jsonl`. Where your account can't write there (after a setup for all users, which lets only administrators change that folder), your entries go to `%LocalAppData%\Ronin Vitals\action-log.jsonl`, and Vitals shows both. A portable copy uses its `Data` folder. Each is one line per entry, newest 500 kept, so the next person to open Vitals can see what was changed here before. Earlier entries sit behind a **Show** bar, show the date, and can't be undone, since an undo only works in the session that made the change. Tech Mode commands and their output are saved there too, cut to 2,000 characters each.
- **The administrator helper checks first.** In an installed or portable copy it verifies the app's files before its first job and refuses if any were changed. It is also not started when a copy of certain Windows libraries (such as `bcrypt.dll` or `version.dll`) sits in the app's folder, because Windows could run that copy as administrator. Vitals says which file and what to do.
- **A folder others can write to is less protected.** An installer run for all users locks its folder and the shared log folder so only administrators can change them. A portable copy on exFAT or FAT32, a per-user install and the single file have no such lock, and Windows lets the app load some libraries placed beside it (the launcher is built not to). Keep those where only you can write, not in a shared folder or Downloads.
- **Tech Mode is the exception.** The console is a real PowerShell session. It bypasses the fix gate, creates no restore point and cannot be undone. It is off by default and meant for someone who knows what they are typing.

Vitals does not ask for administrator rights at launch unless you turn that on in Settings.

## Build and run

You need Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (the app targets .NET 8 and needs its runtime for the tests; the launcher targets .NET 10). Building a release also needs the Visual Studio C++ build tools, because the launcher is compiled to native code.

```bash
git clone https://github.com/PhonicSpider/Ronin-Vitals.git
cd Ronin-Vitals
dotnet build
dotnet test
```

Run the app from `RoninVitals/bin/Debug/net8.0-windows/RoninVitals.exe`. It starts as you; a development build acts as its own admin helper.

To build the release package (a self-contained single-file `RoninVitals.exe`, zipped, with its checksum) run `tools/Publish-Release.ps1`. The result lands in `publish/<version>/`. It builds both the 64-bit and 32-bit packages, each as a single-file zip and a portable zip. The script refuses a version that is already tagged or whose output folder has files, so raise `<Version>` in the three project files first. Add `-Installer` to build the setup programs too (needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)). Add `-Sign` to sign the exes with Azure Artifact Signing; that needs the Azure CLI logged in and a git-ignored `tools/signing.local.json` (see `tools/signing.local.example.json`). A development build never updates itself; only the published single-file app does.

For development, `dotnet watch run` in the `RoninVitals` folder applies most XAML changes live.

## How it is built

WPF on .NET 8, using MVVM with [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet). No other UI framework.

- `Services/VitalsCatalog.cs` defines every area, symptom and check, and the guidance text for each. This is the file to read first.
- A check is a `CheckDefinition`. If it has a `RealCheck`, that function runs on a background thread and returns a `CheckResult`: a status, a friendly sentence, and optionally the command and raw detail that Tech Mode shows.
- The check logic lives in `Services/`: `NetworkDiagnosticsService`, `ConnectionDiagnosticsService`, `LatencyDiagnosticsService`, `WifiDiagnosticsService`, `SpeedTestService`, `SystemDiagnosticsService`, `DriveHealthService`, `EventLogDiagnosticsService` and a few others. Each file's header comment says what it reads and why.
- Fixes are a function plus a safety tier. `SafeFixService` enforces the tier, `ActionLogService` records the result.
- `Services/DebloatCatalog.cs` is the list behind the Debloat screen. Adding an item there is all it takes; `DebloatService` reads and changes it.
- `Analyzer/` holds the Analyzer's engine: the file-table scan (`Engine/NtfsVolumeScanner.cs`), the folder walk, the router that picks between them (`AnalyzerScanner.cs`), and the read-only analysis helpers. The icons are SVG drawings in `Assets/Icon`, turned into shapes in `AnalyzerIcons.cs` by `tools/convert-icons.ps1`. A tool for the Analyzer is one entry in `AnalyzerToolCatalog.cs` (its panel lives in `Analyzer/Tools/`) plus a template for that panel in `Views/AnalyzerToolTemplates.xaml`; a quick action is one entry in `AnalyzerActionCatalog.cs`. The rules behind the tools (`FileRanking`, `WindowsSpaceRules`, `ScanReport`, `EmptyFolderFilter`) are plain classes with their own tests.
- `PowerShellConsoleService` hosts the Tech Mode shell.
- `RoninVitals.Tests` holds the unit tests (xUnit). They cover the catalog, view models and converters. Checks that read the real machine are tested by running them, not mocked.

## Credits

Interface fonts are bundled under the SIL Open Font License: Space Grotesk, Inter and IBM Plex Mono. The license texts are in `RoninVitals/Assets/Fonts`.

## License

Not yet decided. Until one is added, all rights are reserved by the author.
