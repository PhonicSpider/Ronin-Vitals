## Security
- Installed and portable copies check every file before starting, with a Repair button if one is wrong.
- Updates run through a new updater that restores the old version if anything fails.
- Add-ons now live in a Plugins folder, and unsigned ones are skipped with a notice.
- The launcher is native code and can't be fed a planted Windows library.
- An older copy swapped in behind your back is refused; going back on purpose still works and backs up settings.
- New card checks Windows Firewall, administrator prompts and Remote Desktop.
- Updated to a .NET runtime with the latest security patch.

## Storage
- New Analyzer tools: most files, coverage, installed programs, clean-up and a treemap.
- Sizes now show the space files take on disk.
- More Windows space hogs listed.
- Fixed the fast scan showing some folders far too small, mostly Windows' own.

## Networking symptoms
- Networking and Wi-Fi service checks added to the connection cards.
- Networks that block ping are no longer reported as down.

## General
- Needs Windows 10 version 1607 or later, and Windows PowerShell 5.1 or PowerShell 7.
- If PowerShell is blocked, restricted, missing or broken, the check says which and what to do.
- New installer and portable zip, alongside the single file.
- New cards: games, freezes and restarts, sound, printer, USB and Bluetooth, screen, sleep.
- Fixed checks that could pass without having checked anything.
- GPU load on the Home screen.
- One "Save this Report" button that lets you pick where.
