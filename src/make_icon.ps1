$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

function New-IconBitmap {
  param([int]$S)

  $bmp = New-Object System.Drawing.Bitmap($S, $S, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)

  # 圆角方块底
  $m = [single]([Math]::Max(0.5, $S * 0.02))
  $rect = New-Object System.Drawing.RectangleF([single]$m, [single]$m, [single]($S - 2 * $m), [single]($S - 2 * $m))
  $d = [single]($S * 0.47)
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddArc([single]$rect.X, [single]$rect.Y, $d, $d, 180, 90)
  $path.AddArc([single]($rect.Right - $d), [single]$rect.Y, $d, $d, 270, 90)
  $path.AddArc([single]($rect.Right - $d), [single]($rect.Bottom - $d), $d, $d, 0, 90)
  $path.AddArc([single]$rect.X, [single]($rect.Bottom - $d), $d, $d, 90, 90)
  $path.CloseFigure()

  $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect,
      [System.Drawing.Color]::FromArgb(255, 99, 158, 255),
      [System.Drawing.Color]::FromArgb(255, 38, 84, 191),
      [single]90)
  $g.FillPath($grad, $path)
  $grad.Dispose()

  # 顶部高光（裁剪在圆角内）
  $g.SetClip($path)
  $hl = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(24, 255, 255, 255))
  $g.FillEllipse($hl, [single]($rect.X - $S * 0.25), [single]($rect.Y - $S * 0.62), [single]($S * 1.5), [single]($S * 0.95))
  $hl.Dispose()
  $g.ResetClip()
  $path.Dispose()

  $cx = [single]($S / 2.0)
  $cy = [single]($S / 2.0)
  $R = [single]($S * 0.345)

  # 表盘阴影
  $shadow = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(36, 10, 25, 60))
  $g.FillEllipse($shadow, [single]($cx - $R), [single]($cy - $R + $S * 0.012), [single]($R * 2), [single]($R * 2))
  $shadow.Dispose()

  # 白色表盘
  $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
  $g.FillEllipse($white, [single]($cx - $R), [single]($cy - $R), [single]($R * 2), [single]($R * 2))

  # 12 个刻度（小尺寸省略，避免发糊）
  if ($S -ge 40) {
    $tickW = [single]([Math]::Max(1.0, $S * 0.011))
    $tp = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 148, 163, 184), $tickW)
    $tp.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $tp.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    for ($i = 0; $i -lt 12; $i++) {
      $a = $i / 12.0 * 2 * [Math]::PI
      $r1 = $R * 0.84
      $r2 = $R * 0.96
      $x1 = [single]($cx + [Math]::Sin($a) * $r1)
      $y1 = [single]($cy - [Math]::Cos($a) * $r1)
      $x2 = [single]($cx + [Math]::Sin($a) * $r2)
      $y2 = [single]($cy - [Math]::Cos($a) * $r2)
      $g.DrawLine($tp, $x1, $y1, $x2, $y2)
    }
    $tp.Dispose()
  }

  # 指针（10:10:30）
  $darkColor = [System.Drawing.Color]::FromArgb(255, 23, 32, 48)
  $redColor = [System.Drawing.Color]::FromArgb(255, 225, 29, 72)
  $hw = [single]([Math]::Max(1.6, $S * 0.042))
  $mw = [single]([Math]::Max(1.2, $S * 0.030))
  $sw = [single]([Math]::Max(0.9, $S * 0.013))

  $st = $g.Save()
  $g.TranslateTransform($cx, $cy)
  $g.RotateTransform([single]305)
  $hp = [System.Drawing.Pen]::new($darkColor, $hw)
  $hp.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
  $hp.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
  $g.DrawLine($hp, [single]0, [single]0, [single]0, [single](-1 * $R * 0.50))
  $hp.Dispose()
  $g.Restore($st)

  $st = $g.Save()
  $g.TranslateTransform($cx, $cy)
  $g.RotateTransform([single]60)
  $mp = [System.Drawing.Pen]::new($darkColor, $mw)
  $mp.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
  $mp.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
  $g.DrawLine($mp, [single]0, [single]0, [single]0, [single](-1 * $R * 0.76))
  $mp.Dispose()
  $g.Restore($st)

  $st = $g.Save()
  $g.TranslateTransform($cx, $cy)
  $g.RotateTransform([single]180)
  $sp = [System.Drawing.Pen]::new($redColor, $sw)
  $sp.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
  $sp.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
  $g.DrawLine($sp, [single]0, [single]($R * 0.12), [single]0, [single](-1 * $R * 0.86))
  $sp.Dispose()
  $g.Restore($st)

  # 中心点
  $hr = [single]([Math]::Max(1.0, $S * 0.026))
  $hbr = [System.Drawing.SolidBrush]::new($darkColor)
  $g.FillEllipse($hbr, [single]($cx - $hr), [single]($cy - $hr), [single]($hr * 2), [single]($hr * 2))
  $hbr.Dispose()
  $white.Dispose()
  $g.Dispose()
  return $bmp
}

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class IconTools {
  [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
}
"@

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$entries = New-Object System.Collections.ArrayList
foreach ($s in $sizes) {
  $bmp = New-IconBitmap -S $s
  $rect2 = New-Object System.Drawing.Rectangle(0, 0, $s, $s)
  $data = $bmp.LockBits($rect2, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $stride = $data.Stride
  $raw = New-Object byte[] ($stride * $s)
  [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $raw, 0, $raw.Length)
  $bmp.UnlockBits($data)

  $xorSize = $s * $s * 4
  $maskStride = [int]([Math]::Floor(($s + 31) / 32) * 4)
  $maskSize = $maskStride * $s
  $imgSize = $xorSize + $maskSize

  $blob = New-Object System.IO.MemoryStream
  $bw2 = New-Object System.IO.BinaryWriter($blob)
  $bw2.Write([UInt32]40)
  $bw2.Write([Int32]$s)
  $bw2.Write([Int32]($s * 2))
  $bw2.Write([UInt16]1)
  $bw2.Write([UInt16]32)
  $bw2.Write([UInt32]0)
  $bw2.Write([UInt32]$imgSize)
  $bw2.Write([Int32]0)
  $bw2.Write([Int32]0)
  $bw2.Write([UInt32]0)
  $bw2.Write([UInt32]0)
  for ($y = $s - 1; $y -ge 0; $y--) {
    $bw2.Write($raw, ($y * $stride), ($s * 4))
  }
  $zeros = New-Object byte[] $maskSize
  $bw2.Write($zeros, 0, $maskSize)
  $bw2.Flush()
  $img = $blob.ToArray()
  $blob.Dispose()
  [void]$entries.Add(@($s, $img))

  if ($s -eq 256) { $bmp.Save((Join-Path $PSScriptRoot "preview_256.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
  if ($s -eq 32) { $bmp.Save((Join-Path $PSScriptRoot "preview_32.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
  if ($s -eq 16) { $bmp.Save((Join-Path $PSScriptRoot "preview_16.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
  $bmp.Dispose()
}

$count = $entries.Count
$fs = [System.IO.File]::Create((Join-Path $PSScriptRoot "app.ico"))
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$count)
$offset = 6 + 16 * $count
foreach ($e in $entries) {
  $s = [int]$e[0]
  $bytes = [byte[]]$e[1]
  $dim = if ($s -ge 256) { 0 } else { $s }
  $bw.Write([byte]$dim)
  $bw.Write([byte]$dim)
  $bw.Write([byte]0)
  $bw.Write([byte]0)
  $bw.Write([UInt16]1)
  $bw.Write([UInt16]32)
  $bw.Write([UInt32]$bytes.Length)
  $bw.Write([UInt32]$offset)
  $offset += $bytes.Length
}
foreach ($e in $entries) {
  $bw.Write([byte[]]$e[1])
}
$bw.Flush()
$bw.Close()
$fs.Close()
Write-Output ("icon ok: " + $count + " sizes")
