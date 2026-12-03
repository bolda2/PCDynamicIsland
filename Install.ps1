#Requires -Version 5.1
<#
  Builds PC Dynamic Island and installs it for the current user (no admin needed):
    %LOCALAPPDATA%\Programs\PCDynamicIsland\PCDynamicIsland.exe
    Start menu shortcut + Desktop shortcut "PC Dynamic Island"
  Run it again any time to update (the running island is closed first, your settings are kept).
  Uninstall:  .\Install.ps1 -Uninstall
#>
[CmdletBinding()]
param([switch]$Uninstall, [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
$root    = $PSScriptRoot
$proj    = Join-Path $root 'src\PCDynamicIsland\PCDynamicIsland.csproj'
$pub     = Join-Path $root 'artifacts\publish-install'
$dest    = Join-Path $env:LOCALAPPDATA 'Programs\PCDynamicIsland'
$name    = 'PC Dynamic Island'
$menuLnk = Join-Path ([Environment]::GetFolderPath('Programs')) "$name.lnk"
$deskLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) "$name.lnk"

function Stop-Island {
    # the island has no main window (tray app), so it is stopped directly; wait until its files are released
    Get-Process PCDynamicIsland -ErrorAction SilentlyContinue | ForEach-Object {
        $_ | Stop-Process -Force
        $_.WaitForExit(10000) | Out-Null
    }
    Start-Sleep -Milliseconds 500
}

if ($Uninstall) {
    Stop-Island
    Remove-Item $menuLnk, $deskLnk -ErrorAction SilentlyContinue
    Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'PCDynamicIsland' -ErrorAction SilentlyContinue
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Write-Host 'PC Dynamic Island removed (settings in %APPDATA% are kept).' -ForegroundColor Green
    return
}

Write-Host '==> Building (self-contained, no .NET needed on the target PC)' -ForegroundColor Cyan
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }
& dotnet publish $proj -c Release -r win-x64 --self-contained true -p:DebugType=embedded -o $pub -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

Write-Host "==> Installing to $dest" -ForegroundColor Cyan
Stop-Island
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item (Join-Path $pub '*') $dest -Recurse -Force
$exe = Join-Path $dest 'PCDynamicIsland.exe'

$shell = New-Object -ComObject WScript.Shell
foreach ($lnk in @($menuLnk, $deskLnk)) {
    $s = $shell.CreateShortcut($lnk)
    $s.TargetPath = $exe
    $s.WorkingDirectory = $dest
    $s.IconLocation = "$exe,0"
    $s.Description = 'A Dynamic Island for Windows'
    $s.Save()
}
Write-Host "[ OK ] Installed. Shortcuts: Start menu + Desktop ($name)" -ForegroundColor Green

if (-not $NoLaunch) { Start-Process $exe -WorkingDirectory $dest; Write-Host '[ OK ] Started' -ForegroundColor Green }
