param([string]$List, [string]$Out)
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ar = [System.Globalization.CultureInfo]::GetCultureInfo('ar-EG')
$face = New-Object System.Windows.Media.Typeface((New-Object System.Windows.Media.FontFamily('Segoe UI')), [System.Windows.FontStyles]::Normal, [System.Windows.FontWeights]::SemiBold, [System.Windows.FontStretches]::Normal)
New-Item -ItemType Directory -Force $Out | Out-Null
foreach ($line in [System.IO.File]::ReadAllLines($List, [System.Text.Encoding]::UTF8)) {
    $parts = $line.Split("`t"); if ($parts.Count -lt 2) { continue }
    $brush = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Colors]::White)
    $ft = New-Object System.Windows.Media.FormattedText($parts[1], $ar, [System.Windows.FlowDirection]::RightToLeft, $face, 31, $brush, 1.0)
    $padX = 26; $padY = 13
    $w = [Math]::Ceiling($ft.WidthIncludingTrailingWhitespace + 2 * $padX); $h = [Math]::Ceiling($ft.Height + 2 * $padY)
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $bg = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromArgb(0xD9, 0x10, 0x12, 0x18))
    $pen = New-Object System.Windows.Media.Pen((New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromArgb(0x55, 0xFF, 0xFF, 0xFF))), 1.5)
    $dc.DrawRoundedRectangle($bg, $pen, (New-Object System.Windows.Rect(1, 1, ($w - 2), ($h - 2))), ($h / 2 - 1), ($h / 2 - 1))
    # RightToLeft text draws leftwards from its origin: start at the right padding edge
    $dc.DrawText($ft, (New-Object System.Windows.Point(($w - $padX), $padY)))
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap([int]$w, [int]$h, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($dv)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $fs = [System.IO.File]::Create((Join-Path $Out ($parts[0] + '.png'))); $enc.Save($fs); $fs.Close()
}
(Get-ChildItem $Out -Filter *.png).Count
