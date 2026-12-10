param([string]$In, [string]$Out, [string]$Set = 'day', [int]$Width = 2400)
# Lays the island's pictures out on labelled sheets (a dark panel behind each, so the glass edges and glow can be seen), at one common scale per sheet so the sizes stay true.
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class Trimmer {
  public static Rectangle Box(Bitmap b, int margin) {
    var r = new Rectangle(0, 0, b.Width, b.Height);
    var d = b.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    int stride = d.Stride; var px = new byte[Math.Abs(stride) * b.Height];
    Marshal.Copy(d.Scan0, px, 0, px.Length); b.UnlockBits(d);
    int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
    for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (px[y * stride + x * 4 + 3] > 8) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
    if (x1 < 0) return r;
    x0 = Math.Max(0, x0 - margin); y0 = Math.Max(0, y0 - margin); x1 = Math.Min(b.Width - 1, x1 + margin); y1 = Math.Min(b.Height - 1, y1 + margin);
    return new Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
  }
}
'@
New-Item -ItemType Directory -Force $Out | Out-Null

# name -> file (the last picture of a name wins: the weather cards were drawn twice, the later ones are the new look)
$files = @{}
Get-ChildItem $In -Filter *.png | Sort-Object Name | ForEach-Object { $n = $_.BaseName -replace '^\d+-', ''; $files[$n] = $_.FullName }

$day = @(
  @{ File = '01-resting-pill-music-match'; Title = 'The resting pill, music, match bits and the PC mood word'; Scale = 0.85; Items = @(
    @('idle', 'Resting pill, nothing playing'), @('rest', 'Resting pill, music playing (compact, visualizer)'), @('compact', 'Compact extras: score bug, match bubble, privacy dot'),
    @('track', 'Song change card'), @('player', 'Expanded music player'), @('volume', 'Volume bar'),
    @('split', 'Live match beside the pill'), @('split-b', 'Same, right after a goal'),
    @('mood-ok-word', 'PC mood word on the resting pill: comfortable'), @('mood-busy-word', 'PC mood word: busy'), @('mood-hot-word', 'PC mood word: hot'),
    @('mood-ram-word', 'PC mood word: choked (memory)'), @('mood-tired-word', 'PC mood word: tired')) },
  @{ File = '02-pc-mood-cards-and-system'; Title = 'PC mood cards and system cards'; Scale = 0.85; Items = @(
    @('mood-ok', 'PC mood card: comfortable'), @('mood-busy', 'PC mood card: busy'), @('mood-hot', 'PC mood card: hot'), @('mood-ram', 'PC mood card: memory choked (with close-app button)'),
    @('mood-tired', 'PC mood card: tired'), @('system', 'CPU / RAM card'), @('gpu', 'GPU card'), @('thermal', 'Temperatures card'), @('privacy', 'Mic / camera in use')) },
  @{ File = '03-pc-devices-and-network'; Title = 'Battery, network, devices and controls'; Scale = 0.85; Items = @(
    @('battery', 'Battery: plugged in'), @('battery-low', 'Battery: critical'), @('network', 'Network speed'), @('hog', 'Who is eating the internet (with action)'),
    @('hog-paused', 'App paused confirmation'), @('headset', 'Headset connected'), @('brightness', 'Brightness slider'), @('control', 'Control centre (volume, mic, network...)')) },
  @{ File = '04-your-day'; Title = 'Your day: messages, calendar, focus, weather'; Scale = 0.85; Items = @(
    @('message', 'Message notification'), @('clipboard', 'Copied link'), @('calendar', 'Calendar: next meeting'), @('calendar-b', 'Calendar: opened (agenda)'),
    @('focus', 'Focus timer'), @('garden', 'Focus garden'), @('timer', 'Quick timer'), @('shelf', 'Shelf (dropped files)'),
    @('history', 'Notification history'), @('history-b', 'Notification history: opened'),
    @('weather-hot', 'Weather: hot day (felt temperature, clothing tip, heat bar)'), @('weather-cold', 'Weather: cold day'), @('weather-rain', 'Weather: rain'), @('weather-mild', 'Weather: mild day'),
    @('iftar', 'Iftar countdown')) },
  @{ File = '05-smart-safety-and-effects'; Title = 'Link safety, Claude, summaries, voice, alerts and effects'; Scale = 0.85; Items = @(
    @('link', 'Link check: dangerous link'), @('link-ok', 'Link check: fine link'), @('claude', 'Claude Code finished'), @('claude-wait', 'Claude Code needs you'),
    @('summary', 'Daily summary'), @('cannon', 'Ramadan cannon'), @('discord', 'Discord voice room'), @('crash', 'Game crash explained'), @('update', 'Update available'),
    @('ball', 'Morph: the pill turns into a ball'), @('bell', 'Morph: the pill turns into a bell')) },
  @{ File = '06-football-match-flow'; Title = 'Football: before and during the match'; Scale = 0.85; Items = @(
    @('prematch', 'Pre-match card'), @('prematch-b', 'Pre-match: line-ups opened'), @('kickoff', 'Kick-off'), @('danger', 'Danger alert (corner)'),
    @('goal', 'Goal card'), @('yellow', 'Yellow card'), @('red', 'Red card'), @('var', 'VAR check'), @('penalty', 'Penalty goal')) },
  @{ File = '07-football-replays-stats'; Title = 'Football: replays, shoot-out, shot map, table, derby, full time'; Scale = 0.85; Items = @(
    @('replay', 'Goal replay (pitch drawing), early'), @('replay-b', 'Goal replay, later'), @('replay2', 'Second replay (low shot)'), @('shootout', 'Penalty shoot-out'),
    @('shotmap', 'Shot map'), @('table', 'League table'), @('table-b', 'League table: opened'), @('derby', 'Derby day card'), @('fulltime', 'Full time with stats and star player')) },
  @{ File = '08-the-ten-looks'; Title = 'The ten looks of the expanded music player (the island changes look every song, hour or day)'; Scale = 0.85; Items = @(
    @('look-aurora', 'Look 1: Aurora (bars, aurora backdrop)'), @('look-vinyl', 'Look 2: Vinyl (pulse, ambient backdrop)'), @('look-neon-wave', 'Look 3: Neon wave (wave, midnight sky)'),
    @('look-glass', 'Look 4: Glass (dots, glass backdrop)'), @('look-spotlight', 'Look 5: Spotlight (bars, spotlight)'), @('look-lagoon', 'Look 6: Lagoon (wave, ambient)'),
    @('look-pulse', 'Look 7: Pulse (pulse, aurora)'), @('look-constellation', 'Look 8: Constellation (dots, midnight sky)'), @('look-sunrise', 'Look 9: Sunrise (wave, spotlight)'),
    @('look-studio', 'Look 10: Studio (bars, glass)')) },
  @{ File = '09-windows-and-edge-modes'; Title = 'Windows beside the island, the football ticker, and the island away from its place'; Scale = 0.8; Items = @(
    @('win-ask', 'Ask your PC window'), @('win-link-box', 'Link check box'), @('win-quick-note', 'Quick note / reminder box'), @('win-match-room', 'Match room window'),
    @('win-ticker', 'Edge ticker strip: page 1'), @('win-ticker-b', 'Edge ticker strip: page 2'), @('win-ticker-goal', 'Edge ticker strip: goal flash'),
    @('edge-dock-away', 'Right-edge dock: away (slim tab only)'), @('edge-dock-out', 'Right-edge dock: out for a card'),
    @('corner-light-away', 'Corner L: a thin line of light in the corner'), @('corner-light-out', 'Corner L: unfolded for a card'), @('tucked-aside', 'Stepped aside onto the edge')) },
  @{ File = '10-settings-window'; Title = 'Settings window: the whole window, then the top of each of its 13 pages'; Scale = 0.5; Items = @(
    @('settings-window', 'Settings window as it opens'), @('settings-appearance', 'Page: Appearance', 1250), @('settings-island---position', 'Page: Island and position', 1250),
    @('settings-media---lyrics', 'Page: Media and lyrics', 1250), @('settings-football', 'Page: Football', 1250), @('settings-discord', 'Page: Discord', 1250),
    @('settings-spotify', 'Page: Spotify', 1250), @('settings-widgets', 'Page: Widgets', 1250), @('settings-calendar', 'Page: Calendar', 1250),
    @('settings-focus---reminders', 'Page: Focus and reminders', 1250), @('settings-devices', 'Page: Devices', 1250), @('settings-smart-features', 'Page: Smart features', 1250),
    @('settings-launcher---profiles', 'Page: Launcher and profiles', 1250), @('settings-general---updates', 'Page: General and updates', 1250)) }
)
$night = @(
  @{ File = '11-night-look-samples'; Title = 'After dark the island adds a star sky behind its cards (a night-time extra, one of the looks shown on the music player)'; Scale = 0.85; Items = @(
    @('mood-busy', 'PC mood card at night'), @('player', 'Expanded player at night'), @('goal', 'Goal card'), @('calendar-b', 'Calendar opened'), @('summary', 'Daily summary'), @('table-b', 'League table')) }
)
$sheets = if ($Set -eq 'night') { $night } else { $day }

$bg = [System.Drawing.Color]::FromArgb(255, 14, 17, 28)
$panelTop = [System.Drawing.Color]::FromArgb(255, 36, 48, 82); $panelBot = [System.Drawing.Color]::FromArgb(255, 20, 26, 46)
$text = [System.Drawing.Color]::FromArgb(255, 214, 222, 242); $dim = [System.Drawing.Color]::FromArgb(255, 140, 152, 184)
$fTitle = New-Object System.Drawing.Font('Segoe UI Semibold', 30, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$fCap = New-Object System.Drawing.Font('Segoe UI Semibold', 22, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$fSub = New-Object System.Drawing.Font('Segoe UI', 18, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$margin = 40; $gap = 26; $pad = 16; $capH = 40
$meter = [System.Drawing.Graphics]::FromImage((New-Object System.Drawing.Bitmap 4, 4))
$meter.TextRenderingHint = 'AntiAliasGridFit'

$index = 0
foreach ($sh in $sheets) {
    $index++
    $Scale = $sh.Scale
    $cells = @()
    foreach ($it in $sh.Items) {
        $f = $files[$it[0]]
        if (-not $f) { "missing: $($it[0])"; continue }
        $tmp = [System.Drawing.Image]::FromFile($f)
        $copy = New-Object System.Drawing.Bitmap $tmp          # a copy, so the file is not locked
        $tmp.Dispose()
        $box = [Trimmer]::Box($copy, 10)
        $img = $copy.Clone($box, $copy.PixelFormat); $copy.Dispose()
        if ($it.Count -gt 2 -and $img.Height -gt $it[2]) { $top = $img.Clone((New-Object System.Drawing.Rectangle 0, 0, $img.Width, $it[2]), $img.PixelFormat); $img.Dispose(); $img = $top }   # only the top of a long page
        $w = [int]($img.Width * $Scale); $h = [int]($img.Height * $Scale)
        $capW = [int][math]::Ceiling($meter.MeasureString($it[1], $fCap).Width) + 6
        $cw = [math]::Max($w, $capW) + 2 * $pad                       # a cell is never narrower than its caption
        $cells += [pscustomobject]@{ Img = $img; Cap = $it[1]; W = $w; H = $h; CW = $cw; CH = $h + 2 * $pad + $capH }
    }
    # shelves: left to right, a new row when the next cell does not fit
    $rows = @(); $row = @(); $x = $margin
    foreach ($c in $cells) {
        if ($row.Count -gt 0 -and ($x + $c.CW) -gt ($Width - $margin)) { $rows += , $row; $row = @(); $x = $margin }
        $row += $c; $x += $c.CW + $gap
    }
    if ($row.Count -gt 0) { $rows += , $row }
    $head = 110
    $total = $head + $margin
    foreach ($r in $rows) { $total += ($r | Measure-Object -Property CH -Maximum).Maximum + $gap }
    $bmp = New-Object System.Drawing.Bitmap $Width, $total, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear($bg)
    $g.DrawString($sh.Title, $fTitle, (New-Object System.Drawing.SolidBrush $text), $margin, 28)
    $g.DrawString("PC Dynamic Island  -  the island's own pixels, made-up data", $fSub, (New-Object System.Drawing.SolidBrush $dim), $margin + 2, 72)
    $y = $head
    foreach ($r in $rows) {
        $rh = ($r | Measure-Object -Property CH -Maximum).Maximum
        $x = $margin
        foreach ($c in $r) {
            $rect = New-Object System.Drawing.Rectangle $x, $y, $c.CW, $c.CH
            $path = New-Object System.Drawing.Drawing2D.GraphicsPath
            $d = 28
            $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90); $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
            $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90); $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90); $path.CloseFigure()
            $br = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $panelTop, $panelBot, 90
            $g.FillPath($br, $path); $br.Dispose(); $path.Dispose()
            $g.DrawString($c.Cap, $fCap, (New-Object System.Drawing.SolidBrush $text), $x + $pad, $y + 10)
            $g.DrawImage($c.Img, $x + [int](($c.CW - $c.W) / 2), $y + $pad + $capH, $c.W, $c.H)
            $x += $c.CW + $gap
        }
        $y += $rh + $gap
    }
    $g.Dispose()
    $target = Join-Path $Out ($sh.File + '.png')
    $bmp.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose(); foreach ($c in $cells) { $c.Img.Dispose() }
    "{0}: {1}x{2}, {3} pictures, {4:N1} MB" -f $sh.File, $Width, $total, $cells.Count, ((Get-Item $target).Length / 1MB)
}
