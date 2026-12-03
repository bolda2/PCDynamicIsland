<#
.SYNOPSIS  Packs artifacts\publish into an MSIX (and optionally signs it). Windows only; needs the Windows 10/11 SDK (makeappx.exe, signtool.exe).
.EXAMPLE   .\Build-Msix.ps1 -Publisher "CN=Contoso Ltd, O=Contoso Ltd, C=US" -PfxPath C:\certs\codesign.pfx -PfxPasswordEnv PCDI_PFX_PASSWORD
           Without -PfxPath the package is built UNSIGNED (cannot be installed until signed; no fake certificate is ever generated).
#>
param(
  [string]$Version = "0.2.0.0",                       # MSIX versions are 4-part
  [string]$Publisher = "CN=REPLACE_WITH_CERT_SUBJECT", # must equal the signing certificate's Subject
  [string]$PfxPath = "",
  [string]$PfxPasswordEnv = "PCDI_PFX_PASSWORD",       # name of an environment variable that holds the PFX password
  [string]$TimestampUrl = "http://timestamp.digicert.com"
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$publish = Join-Path $root 'artifacts\publish'
if (-not (Test-Path (Join-Path $publish 'PCDynamicIsland.exe'))) { throw "Run Build-And-Package.ps1 first (artifacts\publish\PCDynamicIsland.exe not found)." }

function Find-SdkTool([string]$name) {
  $hit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter $name -ErrorAction SilentlyContinue |
         Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
  if (-not $hit) { throw "$name not found. Install the Windows 10/11 SDK." }
  $hit.FullName
}

$stage = Join-Path $root 'artifacts\msix-stage'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item $stage -ItemType Directory | Out-Null
Copy-Item "$publish\*" $stage -Recurse
Copy-Item (Join-Path $root 'packaging\msix\Assets') (Join-Path $stage 'Assets') -Recurse
(Get-Content (Join-Path $root 'packaging\msix\AppxManifest.xml') -Raw).Replace('@VERSION@', $Version).Replace('@PUBLISHER@', $Publisher) |
  Set-Content (Join-Path $stage 'AppxManifest.xml') -Encoding UTF8

$out = Join-Path $root "artifacts\PCDynamicIsland-$Version-x64.msix"
if (Test-Path $out) { Remove-Item $out -Force }
& (Find-SdkTool 'makeappx.exe') pack /d $stage /p $out /o
if ($LASTEXITCODE -ne 0) { throw "makeappx failed" }

if ($PfxPath) {
  $pw = [Environment]::GetEnvironmentVariable($PfxPasswordEnv)
  if (-not $pw) { throw "Set the environment variable $PfxPasswordEnv to the PFX password." }
  & (Find-SdkTool 'signtool.exe') sign /fd SHA256 /f $PfxPath /p $pw /tr $TimestampUrl /td SHA256 $out
  if ($LASTEXITCODE -ne 0) { throw "signtool failed (does -Publisher match the certificate Subject exactly?)" }
  Write-Host "Signed MSIX: $out"
} else {
  Write-Warning "MSIX built UNSIGNED: $out  (Windows will refuse to install it until it is signed with a trusted certificate)"
}
