<#
.SYNOPSIS
    Copy photos from this computer to an iOS Simulator or Android emulator/phone - guided, with numbered menus.

.DESCRIPTION
    Runs on macOS and Windows (PowerShell 7 `pwsh`, or Windows PowerShell 5.1). Just run it and answer the prompts:
      1. Platform (Android / iOS)     2. Device     3. Source folder     4. Options     5. Destination
    Android: files go to /sdcard/Pictures (or DCIM / Download) so the Gallery - and FaceVault's library scan - see them.
    iOS (macOS only): files go into the simulator's Photos app (FaceVault scans it), or into the app's Documents folder.

    Every prompt can also be given as a parameter to skip it. Press Enter to accept the [default] shown.

.EXAMPLE
    pwsh ./scripts/transfer-photos.ps1
.EXAMPLE
    pwsh ./scripts/transfer-photos.ps1 -Platform android -Source ~/Pictures/Family -Recursive
.EXAMPLE
    pwsh ./scripts/transfer-photos.ps1 -DryRun      # show what would be copied, change nothing
#>
[CmdletBinding()]
param(
    [ValidateSet('android', 'ios')] [string]$Platform,
    [string]$Source,
    [switch]$Recursive,      # include sub-folders and keep the folder structure
    [switch]$NoOverwrite,    # skip files that already exist at the destination
    [switch]$AllFiles,       # copy every file type, not just images
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$isWin = [bool]($IsWindows -or $env:OS -eq 'Windows_NT')
$isMac = [bool]($IsMacOS)
$AppBundleId = 'com.pj.facevault'
$ImageExt = @('.jpg', '.jpeg', '.png', '.heic', '.heif', '.gif', '.webp', '.bmp')

# --- helpers -----------------------------------------------------------------------------------------------

function Write-Step($t)  { Write-Host ""; Write-Host "== $t" -ForegroundColor Cyan }
function Write-Ok($t)    { Write-Host "  OK  $t" -ForegroundColor Green }
function Write-Note($t)  { Write-Host "  $t" -ForegroundColor DarkGray }
function Stop-Script($t) { Write-Host ""; Write-Host "  ERROR  $t" -ForegroundColor Red; exit 1 }

# Numbered menu. Options are objects with a .Label; returns the chosen object. Enter picks the default (1 unless given).
function Select-Option([string]$Title, [object[]]$Options, [int]$Default = 1) {
    Write-Host ""; Write-Host $Title -ForegroundColor Yellow
    for ($i = 0; $i -lt $Options.Count; $i++) { Write-Host ("  {0}. {1}" -f ($i + 1), $Options[$i].Label) }
    while ($true) {
        $a = Read-Host ("Choose 1-{0} [{1}]" -f $Options.Count, $Default)
        if ([string]::IsNullOrWhiteSpace($a)) { return $Options[$Default - 1] }
        $n = 0
        if ([int]::TryParse($a.Trim(), [ref]$n) -and $n -ge 1 -and $n -le $Options.Count) { return $Options[$n - 1] }
        Write-Host "  Please enter a number from 1 to $($Options.Count)." -ForegroundColor Red
    }
}

function Confirm-YesNo([string]$Question, [bool]$Default = $true) {
    $hint = if ($Default) { 'Y/n' } else { 'y/N' }
    while ($true) {
        $a = "$(Read-Host "$Question [$hint]")".Trim().ToLower()
        if ($a -eq '') { return $Default }
        if ($a -in 'y', 'yes') { return $true }
        if ($a -in 'n', 'no') { return $false }
    }
}

function Opt($label, $value, $extra = $null) { [pscustomobject]@{ Label = $label; Value = $value; Extra = $extra } }

function Find-Adb {
    foreach ($root in @($env:ANDROID_HOME, $env:ANDROID_SDK_ROOT, "$env:LOCALAPPDATA\Android\Sdk", "$HOME/Library/Android/sdk", "$HOME/Android/Sdk")) {
        if (-not $root) { continue }
        $p = Join-Path $root (Join-Path 'platform-tools' $(if ($isWin) { 'adb.exe' } else { 'adb' }))
        if (Test-Path $p) { return $p }
    }
    $c = Get-Command adb -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
    return $null
}

# --- 1. platform --------------------------------------------------------------------------------------------

Write-Host ""
Write-Host "FaceVault - copy photos to an emulator / simulator" -ForegroundColor Green
if ($DryRun) { Write-Host "(dry run: nothing will be changed)" -ForegroundColor Yellow }

if (-not $Platform) {
    $platOpts = @(Opt 'Android  (emulator or phone)' 'android')
    if ($isMac) { $platOpts += Opt 'iOS      (simulator)' 'ios' } else { Write-Note 'iOS simulators need a Mac, so only Android is offered here.' }
    $Platform = (Select-Option 'Which platform?' $platOpts).Value
}
if ($Platform -eq 'ios' -and -not $isMac) { Stop-Script 'The iOS Simulator only exists on macOS.' }

# --- 2. device ----------------------------------------------------------------------------------------------

Write-Step 'Device'
$adb = $null; $serial = $null; $udid = $null; $deviceName = $null

if ($Platform -eq 'android') {
    $adb = Find-Adb
    if (-not $adb) { Stop-Script 'adb not found. Install Android Studio / platform-tools, or set ANDROID_HOME.' }
    $devs = @()
    foreach ($line in (& $adb devices -l | Select-Object -Skip 1)) {
        if ($line -match '^(\S+)\s+device\b(.*)$') {
            $s = $Matches[1]; $rest = $Matches[2]
            $name = if ($rest -match 'model:(\S+)') { $Matches[1] } else { $s }
            if ($s -like 'emulator-*') {
                $avd = (& $adb -s $s emu avd name 2>$null | Select-Object -First 1)
                if ($avd -and $avd -notmatch 'error|unknown') { $name = $avd.Trim() }
            }
            $kind = if ($s -like 'emulator-*') { 'emulator' } else { 'phone' }
            $devs += Opt ("{0}  ({1}, {2})" -f $name, $kind, $s) $s $name
        }
    }
    if ($devs.Count -eq 0) { Stop-Script 'No running Android emulator or connected phone. Start one (e.g. pwsh ./src/FaceVault.App/run-android.ps1) and try again.' }
    $d = if ($devs.Count -eq 1) { Write-Note 'Only one device is running - using it.'; $devs[0] } else { Select-Option 'Which device?' $devs }
    $serial = $d.Value; $deviceName = $d.Extra
    Write-Ok $d.Label
}
else {
    if (-not (Get-Command xcrun -ErrorAction SilentlyContinue)) { Stop-Script 'xcrun not found. Install Xcode.' }
    $json = (& xcrun simctl list devices available --json) | ConvertFrom-Json
    $sims = @()
    foreach ($rt in $json.devices.PSObject.Properties) {
        foreach ($s in $rt.Value) {
            if ($s.name -notmatch 'iPhone|iPad') { continue }
            $os = ($rt.Name -replace '.*SimRuntime\.', '') -replace '-', '.' -replace '^iOS\.', 'iOS '
            $sims += [pscustomobject]@{ Name = $s.name; Udid = $s.udid; State = $s.state; Os = $os }
        }
    }
    if ($sims.Count -eq 0) { Stop-Script 'No iOS simulators found. Create one in Xcode.' }
    # Running simulators first, then the rest.
    $sims = @($sims | Sort-Object @{ Expression = { $_.State -ne 'Booted' } }, Os, Name)
    $simOpts = $sims | ForEach-Object { Opt ("{0}  ({1}){2}" -f $_.Name, $_.Os, $(if ($_.State -eq 'Booted') { '  [running]' } else { '' })) $_.Udid $_ }
    $d = if (@($sims | Where-Object State -eq 'Booted').Count -eq 1) {
        $b = $simOpts | Where-Object { $_.Extra.State -eq 'Booted' }
        Write-Note 'Only one simulator is running - using it.'; $b
    } else { Select-Option 'Which simulator?' $simOpts }
    $udid = $d.Value; $deviceName = $d.Extra.Name
    if ($d.Extra.State -ne 'Booted' -and -not $DryRun) {
        Write-Note "Starting $deviceName..."
        & xcrun simctl boot $udid 2>$null | Out-Null
        & open -a Simulator
        & xcrun simctl bootstatus $udid -b 2>$null | Out-Null
    }
    Write-Ok $d.Label
}

# --- 3. source folder -----------------------------------------------------------------------------------------

Write-Step 'Source folder (on this computer)'
while ($true) {
    if (-not $Source) {
        $Source = Read-Host 'Folder with the photos (drag it into this window, or type the path)'
        if ($null -eq $Source) { Stop-Script 'No folder given.' }
    }
    $Source = $Source.Trim().Trim('"').Trim("'")
    if ($Source.StartsWith('~')) { $Source = $HOME + $Source.Substring(1) }
    if ($Source -and (Test-Path -LiteralPath $Source -PathType Container)) { break }
    Write-Host "  Folder not found: $Source" -ForegroundColor Red
    $Source = $null
}
$root = (Resolve-Path -LiteralPath $Source).Path.TrimEnd('\', '/')
$sourceName = Split-Path $root -Leaf
Write-Ok $root

# --- 4. options ------------------------------------------------------------------------------------------------

Write-Step 'Options'
$interactive = -not $PSBoundParameters.ContainsKey('Platform')   # asked everything by menu -> ask options too
$subCount = @(Get-ChildItem -LiteralPath $root -Directory).Count
if (-not $PSBoundParameters.ContainsKey('Recursive') -and $subCount -gt 0) {
    $Recursive = Confirm-YesNo "Include the $subCount sub-folder(s) and keep the folder structure?" $true
}
if (-not $PSBoundParameters.ContainsKey('NoOverwrite')) {
    $NoOverwrite = -not (Confirm-YesNo 'Overwrite files that already exist on the device?' $true)
}
if (-not $PSBoundParameters.ContainsKey('AllFiles')) {
    $AllFiles = -not (Confirm-YesNo 'Copy images only (jpg, png, heic, webp...)?' $true)
}

$gci = @{ LiteralPath = $root; File = $true; Recurse = [bool]$Recursive; ErrorAction = 'SilentlyContinue' }
$files = @(Get-ChildItem @gci | Where-Object { $_.Name -notlike '.*' -and ($AllFiles -or $ImageExt -contains $_.Extension.ToLower()) })
if ($files.Count -eq 0) { Stop-Script 'No matching files in that folder.' }
$totalMB = [math]::Round((($files | Measure-Object Length -Sum).Sum) / 1MB, 1)
Write-Ok "$($files.Count) file(s), $totalMB MB"

# --- 5. destination ---------------------------------------------------------------------------------------------

Write-Step 'Destination'
$mode = $null; $destRoot = $null; $destFolder = $null
if ($Platform -eq 'android') {
    $r = Select-Option 'Where on the device?' @(
        Opt 'Pictures   (shows in Gallery and FaceVault)  - recommended' '/sdcard/Pictures'
        Opt 'DCIM       (camera folder)' '/sdcard/DCIM'
        Opt 'Download' '/sdcard/Download')
    $destRoot = $r.Value; $mode = 'android-media'
}
else {
    $r = Select-Option 'Where on the simulator?' @(
        Opt 'Photos app  (FaceVault scans it)  - recommended' 'photos'
        Opt "FaceVault's Documents folder  (keeps folders)" 'documents')
    $mode = $r.Value
    if ($mode -eq 'documents') {
        $container = (& xcrun simctl get_app_container $udid $AppBundleId data 2>$null)
        if (-not $container) { Stop-Script "FaceVault ($AppBundleId) isn't installed on that simulator. Run ./src/FaceVault.App/run-ios.sh first." }
        $destRoot = Join-Path $container 'Documents'
    }
    else { Write-Note 'The Photos app has no folders and cannot replace a photo: every file is added flat, and re-sending adds a second copy.' }
}
if ($mode -ne 'photos') {
    $fd = Read-Host "Folder name on the device [$sourceName]"
    $destFolder = if ([string]::IsNullOrWhiteSpace($fd)) { $sourceName } else { $fd.Trim().Trim('/', '\') }
}

# --- confirm ---------------------------------------------------------------------------------------------------------

Write-Step 'Summary'
Write-Host "  From        : $root"
Write-Host "  To          : $deviceName  ->  $(if ($mode -eq 'photos') { 'Photos app' } else { $destRoot + '/' + $destFolder })"
Write-Host "  Files       : $($files.Count) ($totalMB MB)$(if ($Recursive) { ', with sub-folders' })"
Write-Host "  Existing    : $(if ($mode -eq 'photos') { 'added again (Photos cannot overwrite)' } elseif ($NoOverwrite) { 'skipped' } else { 'overwritten' })"
if (-not (Confirm-YesNo 'Start copying?' $true)) { Write-Host 'Cancelled.'; exit 0 }
if ($DryRun) {
    $files | Select-Object -First 15 | ForEach-Object { Write-Note ($_.FullName.Substring($root.Length).TrimStart('\', '/')) }
    if ($files.Count -gt 15) { Write-Note "... and $($files.Count - 15) more" }
    Write-Host 'Dry run finished - nothing copied.' -ForegroundColor Yellow; exit 0
}

# --- copy ----------------------------------------------------------------------------------------------------------------

Write-Step 'Copying'
$done = 0; $skipped = 0; $failed = 0; $scan = New-Object System.Collections.Generic.List[string]
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("fv-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null

function Rel($f) { $f.FullName.Substring($root.Length).TrimStart('\', '/').Replace('\', '/') }
function Flush-MediaScan {
    if ($scan.Count -eq 0) { return }
    $cmds = $scan | ForEach-Object {
        $uri = 'file://' + $_.Replace('%', '%25').Replace(' ', '%20').Replace('#', '%23')
        "am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d '$uri' >/dev/null 2>&1"
    }
    & $adb -s $serial shell ($cmds -join '; ') | Out-Null
    $scan.Clear()
}

try {
    for ($i = 0; $i -lt $files.Count; $i++) {
        $f = $files[$i]; $rel = Rel $f
        Write-Progress -Activity 'Copying photos' -Status "$($i + 1) of $($files.Count): $rel" -PercentComplete ((($i + 1) / $files.Count) * 100)
        try {
            if ($mode -eq 'android-media') {
                $dest = "$destRoot/$destFolder/$rel"
                if ($NoOverwrite) {
                    $exists = (& $adb -s $serial shell "test -e '$dest' && echo yes") -match 'yes'
                    if ($exists) { $skipped++; continue }
                }
                $dir = $dest.Substring(0, $dest.LastIndexOf('/'))
                & $adb -s $serial shell "mkdir -p '$dir'" | Out-Null
                & $adb -s $serial push $f.FullName $dest 2>&1 | Out-Null
                if ($LASTEXITCODE -ne 0) { throw "adb push failed" }
                $scan.Add($dest); if ($scan.Count -ge 40) { Flush-MediaScan }
            }
            elseif ($mode -eq 'documents') {
                $dest = Join-Path $destRoot (Join-Path $destFolder $rel)
                if ($NoOverwrite -and (Test-Path -LiteralPath $dest)) { $skipped++; continue }
                New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
                Copy-Item -LiteralPath $f.FullName -Destination $dest -Force
            }
            else {   # iOS Photos
                $src = $f.FullName
                if ($f.Extension -ieq '.webp' -or $f.Extension -ieq '.bmp') {   # Photos rejects these: convert
                    $src = Join-Path $tmp ([IO.Path]::GetFileNameWithoutExtension($f.Name) + '.png')
                    & sips -s format png $f.FullName --out $src 2>&1 | Out-Null
                }
                & xcrun simctl addmedia $udid $src 2>&1 | Out-Null
                if ($LASTEXITCODE -ne 0) { throw "simctl addmedia failed" }
            }
            $done++
        }
        catch { $failed++; Write-Host "  failed: $rel ($($_.Exception.Message))" -ForegroundColor Red }
    }
    if ($mode -eq 'android-media') { Flush-MediaScan }
}
finally {
    Write-Progress -Activity 'Copying photos' -Completed
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Step 'Done'
Write-Ok "$done copied$(if ($skipped) { ", $skipped skipped (already there)" })$(if ($failed) { ", $failed FAILED" })"
if ($Platform -eq 'android') { Write-Note 'Open FaceVault > Scan. If the Gallery does not show them yet, wait a few seconds for the media scan.' }
elseif ($mode -eq 'photos') { Write-Note 'Open FaceVault > Scan (allow Photos access when asked).' }
else { Write-Note "Files are in the app's Documents/$destFolder (use the in-app photo picker, or the scan if you copied to Photos)." }
if ($failed) { exit 2 }
