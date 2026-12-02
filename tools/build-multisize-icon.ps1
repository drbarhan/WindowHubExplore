# SPDX-License-Identifier: MPL-2.0
param(
  [string]$SourcePath = "src/WindowHub/Assets/WindowHub-v0.1.4.ico",
  [string]$OutputPath = "src/WindowHub/Assets/WindowHub-v0.1.5.ico"
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Preserve the approved WH monogram. The existing 96px source includes
# jagged light-colored shadows outside its rounded border. Clip those away
# on a supersampled canvas, then downsample each Windows ICO frame.
$sourceIcon = [System.Drawing.Icon]::new((Resolve-Path $SourcePath).Path)
$source = $sourceIcon.ToBitmap()
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$payloads = New-Object 'System.Collections.Generic.List[byte[]]'
try {
  foreach ($size in $sizes) {
    $renderSize = [Math]::Max(512, 2 * $size)
    $large = [System.Drawing.Bitmap]::new(
      $renderSize, $renderSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bmp = [System.Drawing.Bitmap]::new(
      $size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
      $g = [System.Drawing.Graphics]::FromImage($large)
      $clip = [System.Drawing.Drawing2D.GraphicsPath]::new()
      try {
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $x = [float]($renderSize * 0.039)
        $y = [float]($renderSize * 0.105)
        $w = [float]($renderSize * 0.945)
        $h = [float]($renderSize * 0.875)
        $d = [float]($renderSize * 0.296)
        $clip.AddArc($x, $y, $d, $d, 180, 90)
        $clip.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
        $clip.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
        $clip.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
        $clip.CloseFigure()
        $g.SetClip($clip)
        $g.DrawImage($source, 0, 0, $renderSize, $renderSize)
      } finally { $clip.Dispose(); $g.Dispose() }

      $scaled = [System.Drawing.Graphics]::FromImage($bmp)
      try {
        $scaled.Clear([System.Drawing.Color]::Transparent)
        $scaled.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $scaled.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $scaled.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $scaled.DrawImage($large, 0, 0, $size, $size)
      } finally { $scaled.Dispose() }

      $ms = [System.IO.MemoryStream]::new()
      try {
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $payloads.Add($ms.ToArray())
      } finally { $ms.Dispose() }
    } finally { $bmp.Dispose(); $large.Dispose() }
  }
} finally {
  $source.Dispose()
  $sourceIcon.Dispose()
}

# ICO entries with correct 16/24/32/48/64/128/256 frames.
$buffer = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($buffer)
try {
  $writer.Write([ushort]0)
  $writer.Write([ushort]1)
  $writer.Write([ushort]$sizes.Count)
  $offset = 6 + 16 * $sizes.Count
  for ($i=0; $i -lt $sizes.Count; $i++) {
    $size = $sizes[$i]
    $writer.Write([byte]($size % 256))
    $writer.Write([byte]($size % 256))
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([ushort]1)
    $writer.Write([ushort]32)
    $writer.Write([uint32]$payloads[$i].Length)
    $writer.Write([uint32]$offset)
    $offset += $payloads[$i].Length
  }
  foreach ($bytes in $payloads) { $writer.Write([byte[]]$bytes) }
  $writer.Flush()
  [System.IO.File]::WriteAllBytes($OutputPath, $buffer.ToArray())
} finally {
  $writer.Dispose()
  $buffer.Dispose()
}
Write-Host "Cleaned WH icon generated with frames: $($sizes -join ', ')"
