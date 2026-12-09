param([string]$Cmd = 'tour', [int]$WaitSec = 560, [string]$Exe = '', [string]$Work = '')
# Records the promo tour on a separate copy of the island (its own data folder, so the installed island is never touched) and stops it again.
#   powershell -File tour.ps1                    the whole tour (about 6 minutes; frames go to %TEMP%\PCDynamicIsland-tour, about 1.5 GB)
#   powershell -File tour.ps1 -Cmd tour-test     a short test
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
if (-not $Exe) { $Exe = Join-Path $root 'src\PCDynamicIsland\bin\Release\net8.0-windows10.0.19041.0\PCDynamicIsland.exe' }
if (-not $Work) { $Work = Join-Path $env:TEMP 'pcdi-tour-work' }
if (Get-Process | Where-Object { $_.ProcessName -match '^(VALORANT|fc2\d|cs2)' }) { 'a game is running - not recording'; return }
New-Item -ItemType Directory -Force $Work | Out-Null
$settings = Join-Path $Work 'settings.json'
if (-not (Test-Path $settings)) { '{}' | Set-Content $settings -Encoding utf8 }          # defaults; devsettings.py switches off everything that reads real data
python (Join-Path $PSScriptRoot 'devsettings.py') $settings
$out = Join-Path $env:TEMP $(if ($Cmd -eq 'tour-extra') { 'PCDynamicIsland-tour2' } else { 'PCDynamicIsland-tour' })
Remove-Item (Join-Path $out 'scenes.csv') -ErrorAction SilentlyContinue
$env:PCDI_DATA_DIR = $Work
$env:PCDI_NO_LAUNCH = '1'
$p = Start-Process $Exe -PassThru
Start-Sleep -Seconds 8
Start-Process $Exe -ArgumentList '--widget', $Cmd -Wait
$sw = [Diagnostics.Stopwatch]::StartNew()
while (-not (Test-Path (Join-Path $out 'scenes.csv')) -and $sw.Elapsed.TotalSeconds -lt $WaitSec) { Start-Sleep -Seconds 1 }
Start-Sleep -Seconds 1
Stop-Process -Id $p.Id -Force          # only the copy started here
Remove-Item Env:\PCDI_DATA_DIR; Remove-Item Env:\PCDI_NO_LAUNCH -ErrorAction SilentlyContinue
"recorded in $([int]$sw.Elapsed.TotalSeconds) s: $out"
