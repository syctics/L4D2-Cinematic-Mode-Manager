# Draws a simple app icon (rounded square + short text) and saves it as a .ico with 256 / 48 / 32 / 16 px images.
# Usage: make_icon.ps1 -Out x.ico -Text "CM" -Color "#C0392B"
param([string]$Out, [string]$Text, [string]$Color)
Add-Type -AssemblyName System.Drawing
$c = [Drawing.ColorTranslator]::FromHtml($Color)
$pngs = @()
foreach ($s in 256, 48, 32, 16) {
    $b = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $r = [Math]::Max(2, [int]($s * 0.18)); $w = $s - 1
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc(0, 0, $r * 2, $r * 2, 180, 90); $p.AddArc($w - $r * 2, 0, $r * 2, $r * 2, 270, 90)
    $p.AddArc($w - $r * 2, $w - $r * 2, $r * 2, $r * 2, 0, 90); $p.AddArc(0, $w - $r * 2, $r * 2, $r * 2, 90, 90); $p.CloseFigure()
    $dark = [Drawing.Color]::FromArgb(255, [int]($c.R * 0.45), [int]($c.G * 0.45), [int]($c.B * 0.45))
    $br = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Rectangle 0, 0, $s, $s), $c, $dark, 90
    $g.FillPath($br, $p)
    # a small camera lens ring
    if ($s -ge 32) {
        $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(70, 255, 255, 255)), ([float]($s * 0.05))
        $g.DrawEllipse($pen, [float]($s * 0.18), [float]($s * 0.18), [float]($s * 0.64), [float]($s * 0.64))
    }
    $fs = if ($Text.Length -ge 3) { $s * 0.30 } else { $s * 0.40 }
    $f = New-Object Drawing.Font 'Segoe UI', ([float][Math]::Max(5, $fs)), ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)
    $sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $g.DrawString($Text, $f, [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, 0, $s, $s), $sf)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
    $pngs += , @($s, $ms.ToArray())
}
$o = New-Object IO.MemoryStream; $bw = New-Object IO.BinaryWriter $o
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$pngs.Count)
$off = 6 + 16 * $pngs.Count
foreach ($e in $pngs) {
    $sz = if ($e[0] -ge 256) { 0 } else { $e[0] }
    $bw.Write([byte]$sz); $bw.Write([byte]$sz); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$e[1].Length); $bw.Write([uint32]$off)
    $off += $e[1].Length
}
foreach ($e in $pngs) { $bw.Write($e[1]) }
[IO.File]::WriteAllBytes($Out, $o.ToArray())
