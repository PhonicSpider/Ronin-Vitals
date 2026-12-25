; Built by Publish-Release.ps1 -Installer, which passes AppVersion, Platform, Source (the folder layout) and Output.
#define AppName "Ronin Vitals"

[Setup]
AppId={{7C0B6C0E-5C0B-4E6B-9D53-2B0B1F5C9A41}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Ronin Empire
DefaultDirName={autopf}\{#AppName}
; Windows 10 version 1607, the oldest the app runs on.
MinVersion=10.0.14393
; Always a folder of its own, so locking it never touches anything else in the place that was picked.
AppendDefaultDirName=yes
; The top of a drive may be picked; the code below puts the app in its own folder there.
AllowRootDirectory=yes
DisableDirPage=no
; The one shortcut goes straight into the Start menu, so there is no folder to pick.
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\RoninVitals.exe
Uninstallable=not IsPortable
OutputDir={#Output}
OutputBaseFilename=RoninVitals-{#AppVersion}-{#Platform}-setup
; The app checks this before running a downloaded setup.
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
#if Platform == "win-x64"
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
Compression=lzma2
SolidCompression=yes
; A signed release passes /DSigned and a "vitals" sign tool, which signs setup and the uninstaller it creates.
#ifdef Signed
SignTool=vitals
SignedUninstaller=yes
#endif

[Dirs]
; Add-ons go here. They are loaded only when signed by the app's own publisher.
Name: "{app}\Plugins"

[Tasks]
Name: portable; Description: "Portable copy: keep its data in this folder, with no shortcuts and nothing to uninstall"; Flags: unchecked

[Files]
; portable.txt is left out here and written below only when a portable copy was chosen.
Source: "{#Source}\*"; DestDir: "{app}"; Excludes: "portable.txt"; Flags: recursesubdirs ignoreversion
Source: "{#Source}\portable.txt"; DestDir: "{app}"; Tasks: portable; Flags: ignoreversion
; Add-ons beside a single-file copy being moved.
Source: "{param:ADDONS}\RoninVitals.*.dll"; DestDir: "{app}\Plugins"; Flags: external skipifsourcedoesntexist ignoreversion; Check: HasAddOns

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\RoninVitals.exe"; Check: not IsPortable

[Run]
; When the app's own updater ran setup, it opens the new version itself once it has seen setup succeed.
Filename: "{app}\RoninVitals.exe"; Description: "Start {#AppName}"; Flags: nowait postinstall shellexec; Check: not FromUpdater

[UninstallDelete]
Type: files; Name: "{app}\installed-version.txt"

[Code]
var
  FolderWasNew, Installing, Installed: Boolean;

function IsPortable: Boolean;
begin
  Result := WizardIsTaskSelected('portable');
end;

function HasAddOns: Boolean;
begin
  Result := ExpandConstant('{param:ADDONS}') <> '';
end;

{ The updater asks to be told where setup installed, in this file. }
function FromUpdater: Boolean;
begin
  Result := ExpandConstant('{param:RESULT}') <> '';
end;

{ Ronin Vitals always has a folder of its own under whatever was picked, the top of a drive included. A folder that
  already holds a copy is left as it is, so updating one that was renamed doesn't nest another inside it. }
function OwnFolder(const Picked: String): String;
var
  Path: String;
begin
  Path := RemoveBackslashUnlessRoot(Picked);
  if CompareText(ExtractFileName(Path), '{#AppName}') = 0 then
    Result := Path
  else if (Length(Path) > 3) and FileExists(Path + '\RoninVitals.exe') and FileExists(Path + '\app\RoninVitals.exe') then
    Result := Path
  else
    Result := AddBackslash(Path) + '{#AppName}';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  if CurPageID = wpSelectDir then WizardForm.DirEdit.Text := OwnFolder(WizardForm.DirEdit.Text);
  Result := True;
end;

{ Checks need Windows PowerShell 5.1 or PowerShell 7. }
function InitializeSetup: Boolean;
var
  Installed: String;
  Version: Int64;
  Found: Boolean;
begin
  Found := FileExists(ExpandConstant('{commonpf}\PowerShell\7\pwsh.exe'))
    or (RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\PowerShell\3\PowerShellEngine', 'PowerShellVersion', Installed)
      and StrToVersion(Installed, Version) and (ComparePackedVersion(Version, PackVersionComponents(5, 1, 0, 0)) >= 0));
  if not Found then
    SuppressibleMsgBox('{#AppName} needs Windows PowerShell 5.1 or PowerShell 7, and neither is installed on this PC. Install one, then run setup again.',
      mbCriticalError, MB_OK, IDOK);
  Result := Found;
end;

{ Copies the files at the top of a folder, which is where settings and logs are kept. }
function BackUpFiles(const From, Into: String): Boolean;
var
  Found: TFindRec;
begin
  Result := True;
  if not FindFirst(From + '\*', Found) then exit;
  try
    repeat
      if Found.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0 then
        Result := ForceDirectories(Into) and CopyFile(From + '\' + Found.Name, Into + '\' + Found.Name, False) and Result;
    until not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

{ Installing an older version is allowed, after saying so and saving the settings. Returns why setup should stop, or nothing. }
function AllowOlderVersion(const Folder: String): String;
var
  Recorded: AnsiString;
  Older: String;
  Installed, This: Int64;
  Data: String;
begin
  Result := '';
  if not LoadStringFromFile(Folder + '\installed-version.txt', Recorded) then exit;
  Older := Trim(String(Recorded));
  if not StrToVersion(Older, Installed) or not StrToVersion('{#AppVersion}', This) then exit;
  if ComparePackedVersion(This, Installed) >= 0 then exit;

  if SuppressibleMsgBox('Version ' + Older + ' is installed here, and this setup is the older version {#AppVersion}. Your settings and history are backed up first. Newer features will be gone.'
    + #13#10#13#10 + 'Install the older version?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDYES) <> IDYES then
  begin
    Result := 'Nothing was changed.';
    exit;
  end;

  if DirExists(Folder + '\Data') then Data := Folder + '\Data'
  else Data := ExpandConstant('{commonappdata}\{#AppName}');
  if not BackUpFiles(Data, Data + '\Backup\' + Older + '-' + GetDateTimeString('yyyymmdd-hhnnss', #0, #0)) then
    Result := 'Your settings couldn''t be backed up from ' + Data + ', so nothing was changed. Close anything using that folder and try again.';
end;

{ A running program can't be written to, so this says whether the old copy has finished closing. }
function InUse(const Path: String): Boolean;
begin
  Result := FileExists(Path) and not RenameFile(Path, Path + '.old');
  if not Result and FileExists(Path + '.old') then RenameFile(Path + '.old', Path);
end;

{ The old app files are set aside, not deleted, so a setup that fails or is cancelled can put them back. The new files
  then go into an empty folder, with nothing left over from the old version. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder: String;
  Tries: Integer;
begin
  Folder := ExpandConstant('{app}');
  FolderWasNew := not DirExists(Folder);
  Result := AllowOlderVersion(Folder);
  if Result <> '' then exit;

  Tries := 0;
  while (InUse(Folder + '\RoninVitals.exe') or InUse(Folder + '\app\RoninVitals.exe')) and (Tries < 60) do
  begin
    Sleep(500);
    Tries := Tries + 1;
  end;

  if Tries = 60 then
  begin
    Result := 'Ronin Vitals is still running. Close it and try again.';
    exit;
  end;

  DelTree(Folder + '\app.previous', True, True, True);
  DeleteFile(Folder + '\RoninVitals.exe.previous');
  if DirExists(Folder + '\app') and not RenameFile(Folder + '\app', Folder + '\app.previous') then
  begin
    Result := 'Some of Ronin Vitals'' files are in use. Close anything using its folder and try again.';
    exit;
  end;
  if FileExists(Folder + '\RoninVitals.exe') then
    CopyFile(Folder + '\RoninVitals.exe', Folder + '\RoninVitals.exe.previous', False);
  Installing := True;
end;

procedure DeinitializeSetup;
var
  Folder: String;
begin
  if (not Installing) or Installed then exit;

  Folder := ExpandConstant('{app}');
  if DirExists(Folder + '\app.previous') then
  begin
    DelTree(Folder + '\app', True, True, True);
    RenameFile(Folder + '\app.previous', Folder + '\app');
  end;
  if FileExists(Folder + '\RoninVitals.exe.previous') then
  begin
    CopyFile(Folder + '\RoninVitals.exe.previous', Folder + '\RoninVitals.exe', False);
    DeleteFile(Folder + '\RoninVitals.exe.previous');
  end;
end;

procedure RunIcacls(const Arguments: String);
var
  Code: Integer;
begin
  { On a drive that can't hold permissions (exFAT, FAT32) icacls fails, and the launcher's check is the guard there. }
  Exec(ExpandConstant('{sys}\icacls.exe'), Arguments, '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

{ The PC's shared log: everyone may read it, only administrators may change it. A normal user's entries go to a file of
  their own. The folder may have been made by a normal user, so its owner is taken back too. Only the folder itself is
  changed (no /T), and a link put in its place is removed, so nothing elsewhere can be reached through it. }
procedure LockSharedData;
var
  Folder: String;
  Found: TFindRec;
begin
  Folder := ExpandConstant('{commonappdata}\{#AppName}');
  if FindFirst(Folder, Found) then
  try
    if Found.Attributes and $400 <> 0 then RemoveDir(Folder);
  finally
    FindClose(Found);
  end;
  if not ForceDirectories(Folder) then exit;

  RunIcacls('"' + Folder + '" /setowner *S-1-5-32-544');
  RunIcacls('"' + Folder + '" /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F *S-1-5-18:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Folder: String;
  Lines: TArrayOfString;
begin
  if CurStep <> ssPostInstall then exit;

  Installed := True;
  Folder := ExpandConstant('{app}');
  DelTree(Folder + '\app.previous', True, True, True);
  DeleteFile(Folder + '\RoninVitals.exe.previous');
  { The launcher refuses anything older than this. }
  if not SaveStringToFile(Folder + '\installed-version.txt', '{#AppVersion}', False) then
    SuppressibleMsgBox('Setup couldn''t record the installed version in ' + Folder + ', so an older copy swapped in there would not be noticed.', mbError, MB_OK, IDOK);
  if FromUpdater then
  begin
    SetArrayLength(Lines, 1);
    Lines[0] := Folder;
    SaveStringsToUTF8File(ExpandConstant('{param:RESULT}'), Lines, False);
  end;

  if IsAdminInstallMode and not IsPortable then LockSharedData;

  { Only a folder this install made, and only when installing as administrator. }
  if (not FolderWasNew) or (not IsAdminInstallMode) then exit;

  RunIcacls('"' + Folder + '" /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F *S-1-5-18:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX');
  if IsPortable then
  begin
    CreateDir(Folder + '\Data');
    RunIcacls('"' + Folder + '\Data" /grant *S-1-5-32-545:(OI)(CI)M');
  end;
end;
