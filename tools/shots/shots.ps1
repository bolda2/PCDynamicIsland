param([string]$Work = (Join-Path $env:TEMP 'pcdi-shots-work'), [string]$Out = '', [int]$WaitSec = 420, [switch]$Night, [string]$Cmd = 'tour-shots')
# Runs a separate copy of the island (its own data folder, invisible while it works) that draws one picture per state into <Work>\shots,
# with the look of the user's island. Nothing of the screen is captured and the user's settings are only read, never written.
if (Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(VALORANT|fc2\d|cs2)' }) { 'a game is running - not taking pictures'; return }
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$exe = Join-Path $root 'src\PCDynamicIsland\bin\Release\net8.0-windows10.0.19041.0\PCDynamicIsland.exe'
Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $Work | Out-Null
$settings = Join-Path $Work 'settings.json'
'{}' | Set-Content $settings -Encoding utf8
python (Join-Path $root 'tools\tour\devsettings.py') $settings | Out-Null
$d = Get-Content $settings -Raw | ConvertFrom-Json
# the look only (an allow-list: nothing private is copied)
$real = Get-Content (Join-Path $env:APPDATA 'PCDynamicIsland\settings.json') -Raw | ConvertFrom-Json
$look = 'IslandSkinMode','MarbleFinish','LiquidGlass','VeinGlow','VeinDance','ShapeShift','GalaxyNights','HighlightText','GoldNumbers','CardTopBar','WarmLook','CalmLook','CoverLook',
        'SmartGlowEnabled','DepthEffects','NoticeMotions','SecretAnimations','SpectrumVisualizer','BeatGlow','Ambience','DynamicThemes','ThemeName','CustomAccentHex','AnimationSpeed',
        'AnimationFrameRate','MotionLevel','LookMode','LookIndex','CompactStyleMode','Clock12h','WallpaperColors','ColoredWeatherIcons','WeatherTipArabic','SettingsTheme'
foreach ($k in $look) { if ($real.PSObject.Properties[$k]) { $d | Add-Member -NotePropertyName $k -NotePropertyValue $real.$k -Force } }
# what must stay quiet in a picture session
$off = @{ ScreenVeins = $false; GoldDust = $false; AppAwareLook = $false; DeviceMood = $false; Sidestep = $false; TickerEnabled = $false; ClickThrough = $false; HideWhenIdle = $false; UpdateRepo = ''
          LookMode = 3; LookIndex = 0 }                      # one fixed look (Aurora) so every picture matches; the ten looks have their own sheet
if (-not $Night) { $off['GalaxyNights'] = $false }          # the night sky behind the cards is a night-time extra: the day look is the base
foreach ($k in $off.Keys) { $d | Add-Member -NotePropertyName $k -NotePropertyValue $off[$k] -Force }
$d | ConvertTo-Json -Depth 6 | Set-Content $settings -Encoding utf8
$env:PCDI_DATA_DIR = $Work; $env:PCDI_NO_LAUNCH = '1'
$p = Start-Process $exe -PassThru
$sent = $false
for ($i = 0; $i -lt 30 -and -not $sent; $i++) {
    Start-Sleep -Milliseconds 700
    $r = Start-Process $exe -ArgumentList '--widget', $Cmd -Wait -PassThru
    if ($r.ExitCode -eq 0) { $sent = $true }
}
if (-not $sent) { 'the copy never answered'; Stop-Process -Id $p.Id -Force; return }
$done = Join-Path $Work 'shots\done.txt'
$sw = [Diagnostics.Stopwatch]::StartNew()
while (-not (Test-Path $done) -and $sw.Elapsed.TotalSeconds -lt $WaitSec) { Start-Sleep -Seconds 2 }
Start-Sleep -Seconds 1
Stop-Process -Id $p.Id -Force          # only the copy started here
Remove-Item Env:\PCDI_DATA_DIR -ErrorAction SilentlyContinue; Remove-Item Env:\PCDI_NO_LAUNCH -ErrorAction SilentlyContinue
if ($Out) { New-Item -ItemType Directory -Force $Out | Out-Null; Copy-Item (Join-Path $Work 'shots\*.png') $Out -Force }
"done in $([int]$sw.Elapsed.TotalSeconds) s; pictures: " + @(Get-ChildItem (Join-Path $Work 'shots') -Filter *.png -ErrorAction SilentlyContinue).Count


