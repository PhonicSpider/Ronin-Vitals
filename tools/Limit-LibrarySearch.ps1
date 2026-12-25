<#
.SYNOPSIS
  Makes a built program take the Windows libraries it is linked against from System32 only, never from its own folder.

.DESCRIPTION
  Sets the program's "dependent load flags", which the launcher gets from its linker option. The .NET programs are built from a
  ready-made host that doesn't have it, so a library planted beside one (version.dll, wintrust.dll...) would be loaded into it,
  with administrator rights when it is the helper. Run it before signing: it changes the file. Anything appended to the program
  (the single-file bundle) is left where it is.
#>
param([Parameter(Mandatory)][string]$Path)

$ErrorActionPreference = 'Stop'
$systemFoldersOnly = [uint16]0x800
$loadConfigIndex = 10

$stream = [IO.File]::Open($Path, 'Open', 'ReadWrite')
try {
    $reader = New-Object IO.BinaryReader $stream
    function Read-At([long]$offset, [int]$bytes) {
        $null = $stream.Seek($offset, 'Begin')
        if ($bytes -eq 2) { $reader.ReadUInt16() } else { $reader.ReadUInt32() }
    }

    $header = [long](Read-At 0x3C 4)
    if ((Read-At $header 4) -ne 0x4550) { throw "$Path is not a Windows program" }
    $sectionCount = Read-At ($header + 6) 2
    $optional = $header + 24
    $is64Bit = (Read-At $optional 2) -eq 0x20B
    $directories = $optional + $(if ($is64Bit) { 112 } else { 96 })
    $address = [long](Read-At ($directories + 8 * $loadConfigIndex) 4)
    if ($address -eq 0) { throw "$Path has no load configuration to set" }

    $sections = $optional + (Read-At ($header + 20) 2)
    $configuration = $null
    for ($i = 0; $i -lt $sectionCount; $i++) {
        $section = $sections + 40 * $i
        $start = [long](Read-At ($section + 12) 4)
        if ($address -ge $start -and $address -lt $start + (Read-At ($section + 16) 4)) {
            $configuration = $address - $start + (Read-At ($section + 20) 4)
        }
    }
    if ($null -eq $configuration) { throw "$Path keeps its load configuration somewhere unexpected" }

    $field = $(if ($is64Bit) { 0x4E } else { 0x36 })
    if ((Read-At $configuration 4) -lt $field + 2) { throw "$Path has a load configuration too old to hold the setting" }

    $null = $stream.Seek($configuration + $field, 'Begin')
    $stream.Write([BitConverter]::GetBytes($systemFoldersOnly), 0, 2)
    if ((Read-At ($configuration + $field) 2) -ne $systemFoldersOnly) { throw "The setting did not stick in $Path" }
}
finally { $stream.Dispose() }
