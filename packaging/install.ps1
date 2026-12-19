# VRoid Avatar mod for Trees Hate You - Windows installer.
# Finds the Steam copy of the game, installs BepInEx (the mod loader) and the mod,
# and lets you pick your VRoid avatar (.vrm). Run it through Install.bat.
param(
    [switch]$Uninstall,
    [string]$GameDir = "",
    [string]$Avatar = ""
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$AppIds = @(4171850, 4307190)   # full game, demo
$PluginRel = 'BepInEx\plugins\VRoidTreesHateYou'

function Get-SteamRoots {
    $roots = @()
    foreach ($key in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam') {
        try {
            $p = Get-ItemProperty -Path $key -ErrorAction Stop
            if ($p.SteamPath) { $roots += ($p.SteamPath -replace '/', '\') }
            if ($p.InstallPath) { $roots += $p.InstallPath }
        } catch { }
    }
    $roots += "${env:ProgramFiles(x86)}\Steam"
    return $roots | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique
}

function Get-SteamLibraries {
    $libs = @()
    foreach ($root in Get-SteamRoots) {
        $libs += $root
        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (Test-Path $vdf) {
            foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) {
                $libs += ($m.Groups[1].Value -replace '\\\\', '\')
            }
        }
    }
    return $libs | Where-Object { Test-Path $_ } | Select-Object -Unique
}

function Find-Game {
    foreach ($lib in Get-SteamLibraries) {
        foreach ($id in $AppIds) {
            $manifest = Join-Path $lib "steamapps\appmanifest_$id.acf"
            if (Test-Path $manifest) {
                $m = [regex]::Match((Get-Content $manifest -Raw), '"installdir"\s+"([^"]+)"')
                if ($m.Success) {
                    $dir = Join-Path $lib ("steamapps\common\" + $m.Groups[1].Value)
                    if (Test-Path $dir) { return $dir }
                }
            }
        }
    }
    return $null
}

function Test-GameDir($dir) {
    return $dir -and (Test-Path $dir) -and (Get-ChildItem -Path $dir -Directory -Filter '*_Data' -ErrorAction SilentlyContinue)
}

if (-not $GameDir) { $GameDir = Find-Game }
if (-not (Test-GameDir $GameDir)) {
    Write-Host "Could not find Trees Hate You automatically. Please select the game's folder."
    Write-Host "(In Steam: right-click the game > Manage > Browse local files.)"
    $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
    $dlg.Description = 'Select the Trees Hate You game folder (the one containing the .exe)'
    if ($dlg.ShowDialog() -ne 'OK') { Write-Host 'Cancelled.'; exit 1 }
    $GameDir = $dlg.SelectedPath
    if (-not (Test-GameDir $GameDir)) { Write-Host "That folder does not look like a Unity game folder: $GameDir"; exit 1 }
}
$GameDir = (Resolve-Path $GameDir).Path
Write-Host "Game folder: $GameDir"

$running = Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith($GameDir, [StringComparison]::OrdinalIgnoreCase) }
if ($running) { Write-Host 'Please close the game first, then run this again.'; exit 1 }

if ($Uninstall) {
    $plugin = Join-Path $GameDir $PluginRel
    if (Test-Path $plugin) {
        $avatars = Join-Path $plugin 'Avatars'
        if ((Test-Path $avatars) -and (Get-ChildItem $avatars -Filter *.vrm)) {
            $backup = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'VRoidTreesHateYou Avatars'
            New-Item -ItemType Directory -Force -Path $backup | Out-Null
            Copy-Item (Join-Path $avatars '*.vrm') $backup -Force
            Write-Host "Your avatars were backed up to $backup"
        }
        Remove-Item -Recurse -Force $plugin
        Write-Host 'Removed the VRoid avatar mod.'
    }
    $others = Get-ChildItem (Join-Path $GameDir 'BepInEx\plugins') -ErrorAction SilentlyContinue
    if (-not $others) {
        foreach ($f in 'winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'changelog.txt', 'BepInEx') {
            $p = Join-Path $GameDir $f
            if (Test-Path $p) { Remove-Item -Recurse -Force $p }
        }
        Write-Host 'Removed BepInEx (no other mods were installed).'
    } else {
        Write-Host 'Kept BepInEx because other mods are installed.'
    }
    exit 0
}

# --- BepInEx
if (Test-Path (Join-Path $GameDir 'BepInEx\core\BepInEx.dll')) {
    Write-Host 'BepInEx is already installed; keeping it.'
} else {
    Copy-Item -Path (Join-Path $Here 'payload\windows\*') -Destination $GameDir -Recurse -Force
    Write-Host 'Installed BepInEx mod loader.'
}

# --- the mod
Copy-Item -Path (Join-Path $Here 'payload\plugin\*') -Destination $GameDir -Recurse -Force
$avatarsDir = Join-Path $GameDir "$PluginRel\Avatars"
Write-Host 'Installed the VRoid avatar mod.'

# --- avatar
if (-not $Avatar) {
    $existing = Get-ChildItem $avatarsDir -Filter *.vrm -ErrorAction SilentlyContinue
    if ($existing) { Write-Host 'Choose another VRoid avatar (.vrm) to add, or Cancel to keep the current one.' }
    else { Write-Host 'Now choose your VRoid avatar (the .vrm file exported from VRoid Studio).' }
    $ofd = New-Object System.Windows.Forms.OpenFileDialog
    $ofd.Title = 'Choose your VRoid avatar (.vrm)'
    $ofd.Filter = 'VRM avatar (*.vrm)|*.vrm|All files (*.*)|*.*'
    if ($ofd.ShowDialog() -eq 'OK') { $Avatar = $ofd.FileName }
}
if ($Avatar) {
    Copy-Item $Avatar $avatarsDir -Force
    $cfg = Join-Path $GameDir 'BepInEx\config\com.vroidtreeshateyou.avatar.cfg'
    if (Test-Path $cfg) {
        # Make the newly added avatar the active one.
        $name = Split-Path $Avatar -Leaf
        (Get-Content $cfg) -replace '^AvatarFile = .*$', "AvatarFile = $name" | Set-Content $cfg
    }
    Write-Host "Added avatar: $(Split-Path $Avatar -Leaf)"
}

Write-Host ''
Write-Host 'Done! Start Trees Hate You from Steam as usual.'
Write-Host 'In game: F7 = avatar on/off, F8 = next avatar, F9 = diagnostics file.'
Write-Host "Avatars folder: $avatarsDir"
Start-Process explorer.exe $avatarsDir
