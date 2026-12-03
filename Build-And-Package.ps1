#Requires -Version 5.1
<#
  Builds PC Dynamic Island (self-contained win-x64) and creates:
    artifacts\PCDynamicIsland-win-x64-v<Version>.zip   (ready-to-run app)
    artifacts\PCDynamicIsland-source-v<Version>.zip    (source code)
    artifacts\logs\                                    (restore/publish logs + msbuild binlog)
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Version = '0.1.0'
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$proj = Join-Path $root 'src\PCDynamicIsland\PCDynamicIsland.csproj'
$art  = Join-Path $root 'artifacts'
$pub  = Join-Path $art 'publish'
$logs = Join-Path $art 'logs'

function Fail([string]$m) { Write-Host "[ERROR] $m" -ForegroundColor Red; exit 1 }
function Ok([string]$m)   { Write-Host "[ OK ] $m" -ForegroundColor Green }
function Step([string]$m) { Write-Host "`n==> $m" -ForegroundColor Cyan }

Step 'Checking environment'
if ($env:OS -ne 'Windows_NT') { Fail 'This script must run on Windows (WPF cannot be built elsewhere).' }
if (-not (Test-Path $proj)) { Fail "Project not found: $proj" }
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { Fail 'The .NET SDK is not installed. Install it with:  winget install Microsoft.DotNet.SDK.8   (or https://dotnet.microsoft.com/download/dotnet/8.0)' }
$sdks = @(& dotnet --list-sdks)
if (-not ($sdks | Where-Object { $_ -match '^(8|9|10)\.' })) { Fail ".NET SDK 8 or newer is required. Installed SDKs: $($sdks -join ', ')" }
Ok ".NET SDK found: $($sdks -join ', ')"

Step 'Cleaning previous output'
if (Test-Path $art) { Remove-Item $art -Recurse -Force }
New-Item -ItemType Directory -Force -Path $pub, $logs | Out-Null

Step 'Restoring NuGet packages (needs internet access)'
& dotnet restore $proj -r win-x64 -p:SelfContained=true 2>&1 | Tee-Object -FilePath (Join-Path $logs 'restore.log')
if ($LASTEXITCODE -ne 0) { Fail "dotnet restore failed. See $logs\restore.log" }
Ok 'Restore complete'

Step 'Publishing self-contained win-x64 release'
& dotnet publish $proj -c $Configuration -r win-x64 --self-contained true --no-restore `
    -p:Version=$Version -p:DebugType=embedded -o $pub "-bl:$(Join-Path $logs 'publish.binlog')" 2>&1 |
    Tee-Object -FilePath (Join-Path $logs 'publish.log')
if ($LASTEXITCODE -ne 0) { Fail "dotnet publish failed. See $logs\publish.log" }
$exe = Join-Path $pub 'PCDynamicIsland.exe'
if (-not (Test-Path $exe)) { Fail 'Publish finished but PCDynamicIsland.exe is missing.' }
Ok "Built $exe"

Step 'Creating ZIP packages'
$appZip = Join-Path $art "PCDynamicIsland-win-x64-v$Version.zip"
Compress-Archive -Path (Join-Path $pub '*') -DestinationPath $appZip -Force
$srcZip = Join-Path $art "PCDynamicIsland-source-v$Version.zip"
$stage = Join-Path $art 'src-stage'
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Get-ChildItem $root -Force | Where-Object { $_.Name -notin @('artifacts', 'bin', 'obj', '.git', '.vs') } |
    ForEach-Object { Copy-Item $_.FullName -Destination $stage -Recurse -Force }
Get-ChildItem $stage -Recurse -Directory -Force | Where-Object { $_.Name -in @('bin', 'obj') } |
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $srcZip -Force
Remove-Item $stage -Recurse -Force

Write-Host ''
Ok ("App ZIP    : {0}  ({1:N1} MB)" -f $appZip, ((Get-Item $appZip).Length / 1MB))
Ok ("Source ZIP : {0}  ({1:N1} MB)" -f $srcZip, ((Get-Item $srcZip).Length / 1MB))
Write-Host "`nNext: unzip the app ZIP anywhere (e.g. C:\Apps\PCDynamicIsland) and run PCDynamicIsland.exe." -ForegroundColor Yellow
exit 0
