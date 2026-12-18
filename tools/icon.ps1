$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$base=Split-Path $PSScriptRoot -Parent
$icon=Join-Path $base 'src\app.ico'
$images=foreach($n in @(16,32,48,64,128,256)){
 $bmp=[Drawing.Bitmap]::new($n,$n)
 $g=[Drawing.Graphics]::FromImage($bmp)
 $g.SmoothingMode='AntiAlias'
 $g.ScaleTransform(($n/256.0),($n/256.0))
 $path=[Drawing.Drawing2D.GraphicsPath]::new()
 $path.AddArc(8,8,96,96,180,90)
 $path.AddArc(152,8,96,96,270,90)
 $path.AddArc(152,152,96,96,0,90)
 $path.AddArc(8,152,96,96,90,90)
 $path.CloseFigure()
 $brush=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,256,256),[Drawing.Color]::FromArgb(87,220,248),[Drawing.Color]::FromArgb(45,88,242),55)
 $g.FillPath($brush,$path)
 $g.FillPolygon([Drawing.Brushes]::White,[Drawing.Point[]]@([Drawing.Point]::new(101,60),[Drawing.Point]::new(204,128),[Drawing.Point]::new(101,196)))
 $g.FillRectangle([Drawing.Brushes]::White,64,78,15,100)
 $ms=[IO.MemoryStream]::new()
 $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
 $g.Dispose();$bmp.Dispose();$path.Dispose();$brush.Dispose()
 @{data=$ms.ToArray();size=$n};$ms.Dispose()
}
$w=[IO.BinaryWriter]::new([IO.File]::Create($icon))
try{
 $w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]$images.Count)
 $offset=6+16*$images.Count
 foreach($im in $images){
  $w.Write([byte]($im.size%256));$w.Write([byte]($im.size%256));$w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]32)
  $w.Write([int32]$im.data.Length);$w.Write([int32]$offset);$offset+=$im.data.Length
 }
 foreach($im in $images){$w.Write([byte[]]$im.data)}
}finally{$w.Dispose()}
