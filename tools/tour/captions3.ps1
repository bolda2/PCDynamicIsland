param([string]$List, [string]$Out)
# Arabic captions for the landscape promo, shaped by WPF: id <tab> title <tab> subtitle  ->  <id>.png (transparent, 820 px wide, right aligned)
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ar = [System.Globalization.CultureInfo]::GetCultureInfo('ar-EG')
$en = [System.Globalization.CultureInfo]::GetCultureInfo('en-US')
function New-Face([string]$family, $weight) { New-Object System.Windows.Media.Typeface((New-Object System.Windows.Media.FontFamily($family)), [System.Windows.FontStyles]::Normal, $weight, [System.Windows.FontStretches]::Normal) }
function Has-Arabic([string]$s) { foreach ($c in $s.ToCharArray()) { if ([int]$c -ge 0x0600 -and [int]$c -le 0x06FF) { return $true } }; return $false }
function New-Text([string]$text, $tf, [double]$size, [string]$hex, [double]$width) {
    $brush = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.ColorConverter]::ConvertFromString($hex))
    $rtl = Has-Arabic $text
    $dir = if ($rtl) { [System.Windows.FlowDirection]::RightToLeft } else { [System.Windows.FlowDirection]::LeftToRight }
    $f = New-Object System.Windows.Media.FormattedText($text, $(if ($rtl) { $ar } else { $en }), $dir, $tf, $size, $brush, 1.0)
    $f.MaxTextWidth = $width
    $f.TextAlignment = if ($rtl) { [System.Windows.TextAlignment]::Left } else { [System.Windows.TextAlignment]::Right }   # RTL: Left = the start edge = the right
    return $f
}
$bold = New-Face 'Segoe UI Variable Display' ([System.Windows.FontWeights]::Bold)
$semi = New-Face 'Segoe UI Variable Text' ([System.Windows.FontWeights]::SemiBold)
$W = 820; $pad = 20
New-Item -ItemType Directory -Force $Out | Out-Null
foreach ($line in Get-Content $List -Encoding UTF8) {
    $p = $line -split "`t"
    if ($p.Count -lt 3) { continue }
    $t = New-Text $p[1] $bold 64 '#FFFFFFFF' ($W - 2 * $pad)
    $s = New-Text $p[2] $semi 31 '#FFC3CAD9' ($W - 2 * $pad)
    $h = ($pad + $t.Height + 12 + $s.Height + $pad)
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $dc.DrawText($t, (New-Object System.Windows.Point($pad, $pad)))
    $dc.DrawText($s, (New-Object System.Windows.Point($pad, ($pad + $t.Height + 12))))
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($W, [int][Math]::Ceiling($h), 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($dv)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $fs = [System.IO.File]::Create((Join-Path $Out ($p[0] + '.png'))); $enc.Save($fs); $fs.Close()
}
Get-ChildItem $Out | Measure-Object | Select-Object -ExpandProperty Count
