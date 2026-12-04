param([string]$Out)
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ar = [System.Globalization.CultureInfo]::GetCultureInfo('ar-EG')
$en = [System.Globalization.CultureInfo]::GetCultureInfo('en-US')
function New-Face([string]$family, $weight) { New-Object System.Windows.Media.Typeface((New-Object System.Windows.Media.FontFamily($family)), [System.Windows.FontStyles]::Normal, $weight, [System.Windows.FontStretches]::Normal) }
function New-CaptionText([string]$text, $tf, [double]$size, [string]$hex, [bool]$rtl) {
    $brush = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.ColorConverter]::ConvertFromString($hex))
    $dir = if ($rtl) { [System.Windows.FlowDirection]::RightToLeft } else { [System.Windows.FlowDirection]::LeftToRight }
    $cul = if ($rtl) { $ar } else { $en }
    $f = New-Object System.Windows.Media.FormattedText($text, $cul, $dir, $tf, $size, $brush, 1.0)
    $f.MaxTextWidth = 980; $f.TextAlignment = [System.Windows.TextAlignment]::Center
    return $f
}
function Save-Caption([string]$name, $lines) {
    $W = 1080; $pad = 30
    $h = $pad; foreach ($l in $lines) { $h += $l.Height + 14 }; $h += $pad
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $y = $pad
    foreach ($l in $lines) { $dc.DrawText($l, (New-Object System.Windows.Point(50, $y))); $y += $l.Height + 14 }
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($W, [int][Math]::Ceiling($h), 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($dv)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $fs = [System.IO.File]::Create((Join-Path $Out "$name.png")); $enc.Save($fs); $fs.Close()
}
$bold = New-Face 'Segoe UI' ([System.Windows.FontWeights]::Bold)
$semi = New-Face 'Segoe UI' ([System.Windows.FontWeights]::SemiBold)
$disp = New-Face 'Segoe UI Variable Display' ([System.Windows.FontWeights]::Bold)
$caps = @(
    @('c1', 'جهازك… بقى عايش', 'لويندوز · ببلاش'),
    @('c2', 'بيتحرك مع أغانيك', 'والكيبورد بيتنفّس مع البيس'),
    @('c3', 'جوووون!', 'الجزيرة بتحتفل… والكيبورد بينوّر بألوان فريقك'),
    @('c3b', 'كارت أصفر… كارت أحمر', 'الكارت بيطلع في نص الكيبورد زي الحكم'),
    @('c3c', 'ضربة جزاء!', 'النقطة بتنبض… الشوطة في الزاوية… وألوان فريقك'),
    @('c3d', 'صفّارة النهاية', 'كسبنا؟ موجة بألوان فريقك'),
    @('c4', 'رسايلك بتنزل بهدوء', 'من غير ما تقطع اللي في إيدك'),
    @('c5', 'البينج ضرب وإنت بتلعب؟', 'هيقولك مين السبب… ويوقفه لحد ما تخلّص'),
    @('c6', 'اسحبها لتحت', 'وعلّي الصوت… الكيبورد بيتملي معاك')
)
foreach ($c in $caps) {
    Save-Caption $c[0] @((New-CaptionText $c[1] $bold 82 '#FFFFFFFF' $true), (New-CaptionText $c[2] $semi 42 '#FFB4BCCE' $true))
}
Save-Caption 'end' @((New-CaptionText 'PC Dynamic Island' $disp 86 '#FFFFFFFF' $false), (New-CaptionText 'ببلاش · مفتوح المصدر · لويندوز 10 و 11' $semi 42 '#FFE3CFA6' $true), (New-CaptionText 'github.com/bolda2/PCDynamicIsland' $semi 34 '#FF9AA3B5' $false))
Get-ChildItem $Out | Select-Object Name, Length
