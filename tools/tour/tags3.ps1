param([string]$List, [string]$Out)
# chapter tags and callout labels (Arabic shaped by WPF): id <tab> text <tab> #AARRGGBB <tab> size  ->  <id>.png: a rounded dark pill with the text in it
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ar = [System.Globalization.CultureInfo]::GetCultureInfo('ar-EG')
$en = [System.Globalization.CultureInfo]::GetCultureInfo('en-US')
function New-Face([string]$family, $weight) { New-Object System.Windows.Media.Typeface((New-Object System.Windows.Media.FontFamily($family)), [System.Windows.FontStyles]::Normal, $weight, [System.Windows.FontStretches]::Normal) }
function Has-Arabic([string]$s) { foreach ($c in $s.ToCharArray()) { if ([int]$c -ge 0x0600 -and [int]$c -le 0x06FF) { return $true } }; return $false }
$semi = New-Face 'Segoe UI Variable Text' ([System.Windows.FontWeights]::Bold)
New-Item -ItemType Directory -Force $Out | Out-Null
foreach ($line in Get-Content $List -Encoding UTF8) {
    $p = $line -split "`t"
    if ($p.Count -lt 4) { continue }
    $size = [double]$p[3]
    $rtl = Has-Arabic $p[1]
    $brush = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.ColorConverter]::ConvertFromString($p[2]))
    $dir = if ($rtl) { [System.Windows.FlowDirection]::RightToLeft } else { [System.Windows.FlowDirection]::LeftToRight }
    $f = New-Object System.Windows.Media.FormattedText($p[1], $(if ($rtl) { $ar } else { $en }), $dir, $semi, $size, $brush, 1.0)
    $f.MaxTextWidth = [Math]::Ceiling($f.WidthIncludingTrailingWhitespace) + 6
    $f.TextAlignment = [System.Windows.TextAlignment]::Center
    $padX = $size * 0.62
    $padY = $size * 0.34
    $m = 6
    $w = [int][Math]::Ceiling($f.MaxTextWidth + 2 * $padX + 2 * $m)
    $h = [int][Math]::Ceiling($f.Height + 2 * $padY + 2 * $m)
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $fill = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromArgb(0xD8, 0x0B, 0x0C, 0x12))
    $edge = New-Object System.Windows.Media.Pen($brush, 1.6)
    $dc.DrawRoundedRectangle($fill, $edge, (New-Object System.Windows.Rect($m, $m, ($w - 2 * $m), ($h - 2 * $m))), ($h / 2 - $m), ($h / 2 - $m))
    $dc.DrawText($f, (New-Object System.Windows.Point((($w - $f.MaxTextWidth) / 2), (($h - $f.Height) / 2))))
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($w, $h, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($dv)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $fs = [System.IO.File]::Create((Join-Path $Out ($p[0] + '.png'))); $enc.Save($fs); $fs.Close()
}
Get-ChildItem $Out | Measure-Object | Select-Object -ExpandProperty Count
