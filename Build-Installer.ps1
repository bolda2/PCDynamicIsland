<# Builds the Inno Setup installer from artifacts\publish. Requires Inno Setup 6 (ISCC.exe). Unsigned unless -SignCommand is given. #>
param(
  [string]$Version = "0.2.0",
  [string]$SignCommand = ""     # e.g. 'signtool.exe sign /fd SHA256 /f C:\certs\codesign.pfx /p $p /tr http://timestamp.digicert.com /td SHA256 $f'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not (Test-Path (Join-Path $root 'artifacts\publish\PCDynamicIsland.exe'))) { throw "Run Build-And-Package.ps1 first." }
$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "ISCC.exe not found. Install Inno Setup 6 (winget install JRSoftware.InnoSetup)." }
$isccArgs = @("/DAppVersion=$Version")
if ($SignCommand) { $isccArgs += "/Smysign=$SignCommand" }
& $iscc @isccArgs (Join-Path $root 'installer\PCDynamicIsland.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC failed" }
Write-Host "Installer: artifacts\PCDynamicIsland-Setup-$Version.exe"
if (-not $SignCommand) { Write-Warning "Installer is UNSIGNED (Windows SmartScreen will warn)." }
