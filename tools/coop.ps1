# GTA V co-op setup for Windows, started by coop.cmd. See COOP.md.
# Works with the PowerShell 5.1 that ships with Windows. Keep this file plain ASCII.
param([ValidateSet('update', 'install', 'undo', 'server')][string]$Command = 'update')
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Backup = Join-Path $Root '.coop-backup'
$Added = Join-Path $Backup 'added'
$Server = $env:SERVER_DIR
# A server folder next to this repository, otherwise one in the home folder
if (-not $Server) { $Server = Join-Path (Split-Path -Parent $Root) 'RageCoopServer' }
if (-not $env:SERVER_DIR -and -not (Test-Path -LiteralPath $Server)) { $Server = Join-Path $HOME 'RageCoopServer' }

function Find-Game {
    if ($env:GTA_DIR) { $found = $env:GTA_DIR }
    else {
        $steams = @($env:STEAM_DIR)
        foreach ($key in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam') {
            $p = Get-ItemProperty $key -ErrorAction SilentlyContinue
            if ($p) { $steams += $p.SteamPath; $steams += $p.InstallPath }
        }
        foreach ($steam in ($steams | Where-Object { $_ })) {
            $vdf = Join-Path $steam 'steamapps/libraryfolders.vdf'
            if (-not (Test-Path -LiteralPath $vdf)) { continue }
            foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf), '"path"\s+"([^"]+)"')) {
                # Not Join-Path: it fails for a library on a drive that isn't connected
                $dir = $m.Groups[1].Value.Replace('\\', '\') + '/steamapps/common/Grand Theft Auto V'
                if ([IO.File]::Exists("$dir/GTA5.exe")) { $found = $dir; break }
            }
            if ($found) { break }
        }
    }
    if (-not $found -or -not [IO.File]::Exists("$found/GTA5.exe")) {
        throw 'GTA V Legacy not found. Set its folder first, for example: set GTA_DIR=D:\Games\Grand Theft Auto V'
    }
    return $found
}

function Assert-Closed {
    $running = [bool](Get-Process -Name 'GTA5', 'RageCoop.Server' -ErrorAction SilentlyContinue)
    if (Get-Command Get-CimInstance -ErrorAction SilentlyContinue) {
        $running = $running -or [bool](Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" | Where-Object { $_.CommandLine -like '*RageCoop.Server.dll*' })
    }
    if ($running) { throw 'Close GTA V and the co-op server first.' }
}

# Copy a file, remembering what was there before us
function Install-File($Source, $TargetRoot, $Name, $Relative) {
    $target = "$TargetRoot/$Relative"
    $id = "$Name/$Relative"
    $saved = "$Backup/$id"
    $known = (Test-Path -LiteralPath $saved) -or ((Test-Path -LiteralPath $Added) -and (@(Get-Content -LiteralPath $Added) -ccontains $id))
    if (-not $known) {
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $saved))
        if (Test-Path -LiteralPath $target) { Copy-Item -LiteralPath $target -Destination $saved }
        else { Add-Content -LiteralPath $Added -Value $id }
    }
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
    Copy-Item -LiteralPath $Source -Destination $target -Force
    # Windows blocks downloaded DLLs; .NET would refuse to load them
    try { Unblock-File -LiteralPath $target } catch { }
}

function Install-Server {
    foreach ($f in Get-ChildItem "$Root/prebuilt/server" -File) { Install-File $f.FullName $Server 'server' $f.Name }
}

function Install-Mod {
    $game = Find-Game
    Assert-Closed
    foreach ($f in Get-ChildItem "$Root/prebuilt/client" -File) { Install-File $f.FullName $game 'game' "scripts/RageCoop/$($f.Name)" }
    foreach ($f in Get-ChildItem "$Root/prebuilt/shvdn" -File) {
        # Keep the player's own settings
        if ($f.Extension -eq '.ini' -and (Test-Path -LiteralPath "$game/$($f.Name)")) { continue }
        Install-File $f.FullName $game 'game' $f.Name
    }
    if (Test-Path -LiteralPath $Server) { Install-Server; Write-Host "Server updated: $Server" }
    Write-Host "Installed co-op mod $((Get-Content "$Root/prebuilt/VERSION").Trim()) in: $game"
    if (-not ((Test-Path -LiteralPath "$game/ScriptHookV.dll") -and (Test-Path -LiteralPath "$game/dinput8.dll"))) {
        Write-Host 'MISSING: Script Hook V. Get it from dev-c.com, see COOP.md.'
    }
}

function Undo-Mod {
    if (-not (Test-Path -LiteralPath $Backup)) { throw 'Nothing to undo.' }
    $game = Find-Game
    Assert-Closed
    foreach ($pair in @(@('game', $game), @('server', $Server))) {
        $from = Join-Path $Backup $pair[0]
        if (-not (Test-Path -LiteralPath $from)) { continue }
        [void][IO.Directory]::CreateDirectory($pair[1])
        Get-ChildItem -LiteralPath $from | Copy-Item -Destination $pair[1] -Recurse -Force
    }
    if (Test-Path -LiteralPath $Added) {
        foreach ($id in Get-Content -LiteralPath $Added) {
            $name, $relative = $id -split '/', 2
            if ($name -eq 'game') { $file = "$game/$relative" } else { $file = "$Server/$relative" }
            if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
        }
    }
    Remove-Item -LiteralPath $Backup -Recurse -Force
    Write-Host 'Everything is back to how it was before the first install.'
}

function Start-Server {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (dotnet --list-runtimes | Select-String 'Microsoft.NETCore.App 6\.')) {
        throw 'The server needs the .NET 6 runtime.'
    }
    if (-not (Test-Path -LiteralPath "$Server/RageCoop.Server.dll")) { Install-Server }
    Push-Location -LiteralPath $Server
    try { dotnet RageCoop.Server.dll } finally { Pop-Location }
}

try {
    switch ($Command) {
        'update' {
            git -C $Root pull --ff-only
            if ($LASTEXITCODE -ne 0) { throw 'Could not get the update, see the message above.' }
            # The update may have changed this script
            & $PSCommandPath install
            exit $LASTEXITCODE
        }
        'install' { Install-Mod }
        'undo' { Undo-Mod }
        'server' { Start-Server }
    }
    exit 0
}
catch {
    Write-Host "Error: $($_.Exception.Message)"
    exit 1
}
