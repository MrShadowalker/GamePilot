# Rebuild the checked-in Windows icon from the same paths used by the desktop.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$desktop = Join-Path $PSScriptRoot '../src/Desktop'
[xml]$svg = Get-Content "$desktop/Brand/mark.svg" -Raw
$brushes = [Windows.Media.BrushConverter]::new()
$arc = [Windows.Media.LinearGradientBrush]::new()
$arc.EndPoint = [Windows.Point]::new(0.35,1)
foreach ($stop in $svg.svg.defs.linearGradient.stop) {
    $arc.GradientStops.Add([Windows.Media.GradientStop]::new($brushes.ConvertFromString($stop.'stop-color').Color,[double]$stop.offset))
}
$sizes = 16,20,24,32,40,48,64,96,128,256
$frames = foreach ($size in $sizes) {
    $v = [Windows.Media.DrawingVisual]::new()
    $dc = $v.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size/100,$size/100))
    $dc.DrawRoundedRectangle($brushes.ConvertFromString('#081224'),$null,[Windows.Rect]::new(0,0,100,100),23,23)
    $dc.PushTransform([Windows.Media.TranslateTransform]::new(6,6))
    $dc.PushTransform([Windows.Media.ScaleTransform]::new(.88,.88))
    foreach ($path in $svg.svg.path) {
        $color = if ($path.id -eq 'orbit') { $arc } else { $brushes.ConvertFromString($path.fill) }
        $dc.DrawGeometry($color,$null,[Windows.Media.Geometry]::Parse($path.d))
    }
    $dc.Pop(); $dc.Pop(); $dc.Pop(); $dc.Close()
    $bmp = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($v)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $stream = [IO.MemoryStream]::new()
    $encoder.Save($stream)
    [pscustomobject]@{ Size=$size; Bytes=$stream.ToArray() }
    $stream.Dispose()
}
$buffer = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($buffer)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16*$frames.Count
    foreach ($frame in $frames) {
        $edge = [byte]($frame.Size % 256)
        $writer.Write($edge); $writer.Write($edge); $writer.Write([uint16]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([int]$frame.Bytes.Length); $writer.Write([int]$offset)
        $offset += $frame.Bytes.Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Bytes) }
    [IO.File]::WriteAllBytes("$desktop/pilot.ico",$buffer.ToArray())
} finally { $writer.Dispose(); $buffer.Dispose() }
