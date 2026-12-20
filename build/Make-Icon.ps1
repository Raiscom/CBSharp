#requires -Version 7.0
param(
    [ValidateRange(1,4)][int]$Design = 1,
    [switch]$PreviewOnly
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase, PresentationCore, PresentationFramework
$target = [IO.Path]::Combine($PSScriptRoot, '..', 'src', 'CBSharp', 'Assets')
$docs = [IO.Path]::Combine($PSScriptRoot, '..', 'docs')
[IO.Directory]::CreateDirectory($docs) | Out-Null
$sizes = @(16,20,24,32,40,48,64,96,128,256)
$frames = [Collections.Generic.List[byte[]]]::new()

function New-Ink([string]$color, [string]$end, [double]$angle = 60) {
    $from = [Windows.Media.ColorConverter]::ConvertFromString($color)
    if (!$end) { return [Windows.Media.SolidColorBrush]::new($from) }
    $to = [Windows.Media.ColorConverter]::ConvertFromString($end)
    return [Windows.Media.LinearGradientBrush]::new($from, $to, $angle)
}
function Write-Shape($ink, [string]$path) {
    $dc.DrawGeometry($ink, $null, [Windows.Media.Geometry]::Parse($path))
}
function Write-Tile($ink, $x, $y, $width, $height, $radius) {
    $dc.DrawRoundedRectangle($ink, $null, [Windows.Rect]::new($x,$y,$width,$height), $radius, $radius)
}
function Write-Sharp($ink, [double]$x, [double]$y, [double]$width) {
    # Keep counters open even on the smallest notification-area icons.
    if ($size -le 24) {
        $unit = 128.0 / $size
        $extent = if ($width/$unit -ge 6.7) { 7 } else { 5 }
        $px = [Math]::Clamp([Math]::Round(($x+$width/2)/$unit-$extent/2), 0.0, [double]($size-$extent))
        $py = [Math]::Clamp([Math]::Round(($y+$width/2)/$unit-$extent/2), 0.0, [double]($size-$extent))
        $dc.PushTransform([Windows.Media.TranslateTransform]::new(($px*$unit),($py*$unit)))
        $dc.PushTransform([Windows.Media.ScaleTransform]::new($unit,$unit))
        if ($extent -eq 5) { Write-Shape $ink 'F1 M1,0 H2 V5 H1 Z M3,0 H4 V5 H3 Z M0,1 H5 V2 H0 Z M0,3 H5 V4 H0 Z' }
        else { Write-Shape $ink 'F1 M2,0 H3.5 L2.5,7 H1 Z M5,0 H6.5 L5.5,7 H4 Z M0.5,1.5 H7 V3 H0.5 Z M0,4 H6.5 V5.5 H0 Z' }
        $dc.Pop()
        $dc.Pop()
        return
    }
    $dc.PushTransform([Windows.Media.TranslateTransform]::new($x,$y))
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($width/40,$width/40))
    Write-Shape $ink 'F1 M12,1 H19 L13,39 H6 Z M27,1 H34 L28,39 H21 Z M3,9 H40 L39,16 H2 Z M1,24 H38 L37,31 H0 Z'
    $dc.Pop()
    $dc.Pop()
}
function New-Stamp($visual, $width, $height) {
    $stamp = [Windows.Media.Imaging.RenderTargetBitmap]::new($width, $height, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $stamp.Render($visual)
    $stamp.Freeze()
    return $stamp
}
function ConvertTo-PngBytes($bitmap) {
    $stream = [IO.MemoryStream]::new()
    try {
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $encoder.Save($stream)
        return ,$stream.ToArray()
    } finally { $stream.Dispose() }
}

# 128-unit outlines. C, B and sharp are drawn directly, without a text font.
function New-Emblem([int]$variant, [int]$size) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $dc = $visual.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size/128.0,$size/128.0))
    $white = [Windows.Media.Brushes]::White
    switch ($variant) {
        1 {
            # Three arcs of the radial picker frame a recessed B.
            Write-Shape (New-Ink '#352C5D' '#171324') 'M86,64 C86,42 98,30 84,20 A49,49 0 1 0 84,108 C98,98 86,86 86,64 Z'
            Write-Shape (New-Ink '#D7C8FF' '#9980FF') 'M12.1,31.7 A59,59 0 0 1 105,25 L91,39 A39,39 0 0 0 29.4,41.7 Z'
            Write-Shape (New-Ink '#A58DFF' '#7741F9') 'M10.1,35.2 A59,59 0 0 0 10.1,92.8 L27.4,82.8 A39,39 0 0 1 27.4,45.2 Z'
            Write-Shape (New-Ink '#7741F9' '#5234E1') 'M12.1,96.3 A59,59 0 0 0 105,103 L91,89 A39,39 0 0 1 29.4,86.3 Z'
            if ($size -eq 16) {
                Write-Shape $white 'M40,32 H64 Q80,32 80,48 Q80,59 73,63 Q81,67 81,79 Q81,96 64,96 H40 Z M52,44 V56 H63 Q69,56 69,50 Q69,44 63,44 Z M52,68 V84 H63 Q70,84 70,76 Q70,68 63,68 Z'
            } else {
                Write-Shape $white 'M40,36 H62 C84,36 86,57 75,63 C89,69 85,92 63,92 H40 Z M53,47 V58 H62 C71,58 71,47 62,47 Z M53,69 V81 H63 C73,81 73,69 63,69 Z'
            }
            Write-Sharp (New-Ink '#AA8AFF' '#754AF2') 87 44 40
        }
        2 {
            # Open interlaced strokes, with the upper counter folded over the C.
            Write-Shape (New-Ink '#CAC7FF' '#8370FF' 90) 'M3,61 C7,36 27,18 53,18 H77 L73,37 H51 C35,37 26,50 24,64 C22,78 29,88 42,88 H55 L51,107 H40 C13,107 -2,87 3,61 Z'
            Write-Shape (New-Ink '#7151DC' '#3F2496' 25) 'M40,88 H55 L51,107 H35 Z'
            Write-Shape (New-Ink '#AA97FF' '#6239F3' 80) 'M60,18 H79 C110,18 111,48 92,60 C111,74 94,107 67,107 H35 L48,44 H68 L66,54 H75 C87,54 92,37 79,37 H56 Z M63,71 L59,88 H70 C82,88 87,71 76,71 Z'
            Write-Sharp (New-Ink '#5AE0CD' '#129B92') 91 87 36
        }
        3 {
            # Compact terminal key with a superscript sharp.
            Write-Tile (New-Ink '#8B82AB' '#352C4E') 3 3 122 122 32
            Write-Tile (New-Ink '#332F4B' '#14121D') 5 5 118 118 30
            $dc.PushTransform([Windows.Media.TranslateTransform]::new(4,2))
            Write-Shape $white 'M48,41 V55 H42 C34,55 29,61 29,71 C29,81 34,87 42,87 H48 V101 H42 C24,101 14,89 14,71 C14,53 24,41 42,41 Z'
            Write-Shape $white 'M53,41 H74 C96,41 98,63 87,70 C101,77 96,101 75,101 H53 Z M66,53 V64 H74 C82,64 82,53 74,53 Z M66,76 V89 H75 C84,89 84,76 75,76 Z'
            $dc.Pop()
            Write-Sharp (New-Ink '#DCFF82') 85 13 31
        }
        4 {
            # A clipboard clamp shaped like a number sign.
            Write-Shape (New-Ink '#A37CFC' '#5232DB' 65) 'M33,20 H37 V28 Q37,46 55,46 H73 Q91,46 91,28 V20 H95 Q116,20 116,41 V102 Q116,123 95,123 H33 Q12,123 12,102 V41 Q12,20 33,20 Z'
            Write-Sharp (New-Ink '#AC90FF' '#6C45EA') 43 2 42
            Write-Shape $white 'M59,60 L52,70 C42,62 33,70 33,82 C33,94 42,102 52,93 L60,103 C44,118 20,107 20,82 C20,58 42,45 59,60 Z'
            Write-Shape $white 'M64,54 H86 C108,54 111,75 99,81 C113,87 108,110 87,110 H64 Z M77,65 V76 H86 C95,76 95,65 86,65 Z M77,87 V99 H87 C97,99 97,87 87,87 Z'
        }
    }
    $dc.Pop()
    $dc.Close()
    return New-Stamp $visual $size $size
}
function Write-Preview([int[]]$variants, [string]$name) {
    $canvas = [Windows.Media.DrawingVisual]::new()
    $dc = $canvas.RenderOpen()
    $many = $variants.Count -gt 1
    $width = if ($many) { 800 } else { 536 }
    $height = if ($many) { 296 } else { 160 }
    Write-Tile (New-Ink '#1B1B22') 0 0 $width $height 0
    if ($many) { Write-Tile (New-Ink '#F2F1F7') 0 232 $width 64 0 }
    else { Write-Tile (New-Ink '#F2F1F7') 160 80 ($width-160) 80 0 }
    foreach ($variant in $variants) {
        if ($many) {
            $center = $variant * 200 - 100
            $number = [Windows.Media.FormattedText]::new("$variant", [cultureinfo]::InvariantCulture,
                [Windows.FlowDirection]::LeftToRight, [Windows.Media.Typeface]::new('Segoe UI Semibold'),
                18, (New-Ink '#D7D6E4'), 1)
            $dc.DrawText($number,[Windows.Point]::new(($center-$number.Width/2),10))
            $dc.DrawImage((New-Emblem $variant 112), [Windows.Rect]::new(($center-56),46,112,112))
            $pos = $center-69
            $row = 200
            $delta = 64
            $thumbs = @(16,20,24,32)
        } else {
            $dc.DrawImage((New-Emblem $variant 128), [Windows.Rect]::new(16,16,128,128))
            $pos = 177
            $row = 40
            $delta = 80
            $thumbs = @(16,20,24,32,40,48,64)
        }
        foreach ($size in $thumbs) {
            $stamp = New-Emblem $variant $size
            foreach ($y in @($row,($row+$delta))) {
                $dc.DrawImage($stamp, [Windows.Rect]::new($pos,($y-$size/2),$size,$size))
            }
            $pos += $size + 15
        }
    }
    $dc.Close()
    [IO.File]::WriteAllBytes([IO.Path]::Combine($docs,$name), (ConvertTo-PngBytes (New-Stamp $canvas $width $height)))
}
Write-Preview @(1,2,3,4) 'IconOptions.png'
if ($PreviewOnly) { return }
Write-Preview @($Design) 'Icon.png'
[IO.Directory]::CreateDirectory($target) | Out-Null
foreach ($size in $sizes) {
    $bytes = ConvertTo-PngBytes (New-Emblem $Design $size)
    if ($size -eq 128) { [IO.File]::WriteAllBytes([IO.Path]::Combine($target,'Mark.png'),$bytes) }
    $frames.Add($bytes)
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create([IO.Path]::Combine($target,'CBSharp.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6+16*$sizes.Count
    for ($i=0; $i -lt $sizes.Count; $i++) {
        $dim = [byte]($sizes[$i] % 256)
        $writer.Write($dim)
        $writer.Write($dim)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$frames[$i].Length)
        $writer.Write([int]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($frame in $frames) { $writer.Write($frame) }
} finally { $writer.Dispose() }
