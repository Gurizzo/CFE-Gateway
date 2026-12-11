# Dibuja el ícono de la app (propio, sin recursos de terceros) y lo guarda como icono.png e icono.ico.
#   powershell -ExecutionPolicy Bypass -File assets\generar-icono.ps1
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function Dibujar([int]$lado) {
    $bmp = New-Object System.Drawing.Bitmap $lado, $lado
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $lado / 256.0

    # Fondo redondeado azul
    $fondo = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = 56 * $s; $m = 8 * $s; $w = $lado - 2 * $m
    $fondo.AddArc($m, $m, $r, $r, 180, 90); $fondo.AddArc($m + $w - $r, $m, $r, $r, 270, 90)
    $fondo.AddArc($m + $w - $r, $m + $w - $r, $r, $r, 0, 90); $fondo.AddArc($m, $m + $w - $r, $r, $r, 90, 90)
    $fondo.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 21, 101, 192))), $fondo)

    # Hoja con la esquina doblada
    $hoja = New-Object System.Drawing.Drawing2D.GraphicsPath
    $x = 62 * $s; $y = 36 * $s; $ancho = 132 * $s; $alto = 180 * $s; $pliegue = 38 * $s
    $hoja.AddLines(@(
        (New-Object System.Drawing.PointF $x, $y),
        (New-Object System.Drawing.PointF ($x + $ancho - $pliegue), $y),
        (New-Object System.Drawing.PointF ($x + $ancho), ($y + $pliegue)),
        (New-Object System.Drawing.PointF ($x + $ancho), ($y + $alto)),
        (New-Object System.Drawing.PointF $x, ($y + $alto))))
    $hoja.CloseFigure()
    $g.FillPath([System.Drawing.Brushes]::White, $hoja)
    $doblez = @(
        (New-Object System.Drawing.PointF ($x + $ancho - $pliegue), $y),
        (New-Object System.Drawing.PointF ($x + $ancho - $pliegue), ($y + $pliegue)),
        (New-Object System.Drawing.PointF ($x + $ancho), ($y + $pliegue)))
    $g.FillPolygon((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 187, 222, 251))), $doblez)

    # Renglones
    $gris = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 144, 164, 174))
    foreach ($i in 0..2) { $g.FillRectangle($gris, $x + 18 * $s, $y + (78 + 22 * $i) * $s, ($ancho - 36 * $s) * (1 - 0.18 * $i), 9 * $s) }

    # Texto CFE
    $fuente = New-Object System.Drawing.Font 'Segoe UI', (30 * $s), ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawString('CFE', $fuente, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 21, 101, 192))), $x + 14 * $s, $y + 20 * $s)

    # Sello verde con tilde
    $cx = 178 * $s; $cy = 186 * $s; $rc = 46 * $s
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 46, 125, 50))), $cx - $rc, $cy - $rc, 2 * $rc, 2 * $rc)
    $lapiz = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), (12 * $s)
    $lapiz.StartCap = 'Round'; $lapiz.EndCap = 'Round'; $lapiz.LineJoin = 'Round'
    $g.DrawLines($lapiz, @(
        (New-Object System.Drawing.PointF ($cx - 22 * $s), ($cy + 2 * $s)),
        (New-Object System.Drawing.PointF ($cx - 6 * $s), ($cy + 18 * $s)),
        (New-Object System.Drawing.PointF ($cx + 24 * $s), ($cy - 16 * $s))))
    $g.Dispose()
    return $bmp
}

$carpeta = $PSScriptRoot
$tamanios = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($t in $tamanios) {
    $bmp = Dibujar $t
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($t -eq 256) { $bmp.Save((Join-Path $carpeta 'icono.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    ,$ms.ToArray()
}

# .ico con imágenes PNG adentro (formato válido desde Windows Vista)
$salida = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $salida
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$tamanios.Count)
$desplazamiento = 6 + 16 * $tamanios.Count
for ($i = 0; $i -lt $tamanios.Count; $i++) {
    $t = $tamanios[$i]; $lado = if ($t -ge 256) { 0 } else { $t }
    $bw.Write([byte]$lado); $bw.Write([byte]$lado); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$desplazamiento)
    $desplazamiento += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $carpeta 'icono.ico'), $salida.ToArray())
Write-Host "Listo: icono.png e icono.ico en $carpeta"
