param([string]$Output=(Join-Path $PSScriptRoot '..\app.ico'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$buffers=@()
foreach($n in @(16,32,48,256)) {
  $bitmap=[Drawing.Bitmap]::new($n,$n,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g=[Drawing.Graphics]::FromImage($bitmap)
  $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.ScaleTransform($n/32.0,$n/32.0)
  $path=[Drawing.Drawing2D.GraphicsPath]::new()
  $path.AddArc(1,1,9,9,180,90);$path.AddArc(22,1,9,9,270,90);$path.AddArc(22,22,9,9,0,90);$path.AddArc(1,22,9,9,90,90);$path.CloseFigure()
  $bg=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,31,48,66))
  $g.FillPath($bg,$path)
  $teal=[Drawing.Pen]::new([Drawing.Color]::FromArgb(255,86,204,237),2.3)
  $white=[Drawing.Pen]::new([Drawing.Color]::White,2.3)
  foreach($pen in @($teal,$white)){$pen.StartCap=[Drawing.Drawing2D.LineCap]::Round;$pen.EndCap=[Drawing.Drawing2D.LineCap]::Round;$pen.LineJoin=[Drawing.Drawing2D.LineJoin]::Round}
  $g.DrawLines($teal,[Drawing.PointF[]]@([Drawing.PointF]::new(7,11),[Drawing.PointF]::new(24,11),[Drawing.PointF]::new(20,7)))
  $g.DrawLine($teal,24,11,20,15)
  $g.DrawLines($white,[Drawing.PointF[]]@([Drawing.PointF]::new(25,21),[Drawing.PointF]::new(8,21),[Drawing.PointF]::new(12,17)))
  $g.DrawLine($white,8,21,12,25)
  $stream=[IO.MemoryStream]::new();$bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
  $buffers+=@(@{Size=$n;Bytes=$stream.ToArray()})
  $stream.Dispose();$teal.Dispose();$white.Dispose();$bg.Dispose();$path.Dispose();$g.Dispose();$bitmap.Dispose()
}
$resolved=[IO.Path]::GetFullPath($Output)
$fs=[IO.File]::Open($resolved,[IO.FileMode]::Create);$writer=[IO.BinaryWriter]::new($fs)
try {
  $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$buffers.Count)
  $off=6+16*$buffers.Count
  foreach($b in $buffers){
    $size=if($b.Size -eq 256){0}else{$b.Size}
    $writer.Write([byte]$size);$writer.Write([byte]$size);$writer.Write([byte]0);$writer.Write([byte]0);$writer.Write([uint16]1);$writer.Write([uint16]32)
    $writer.Write([uint32]$b.Bytes.Length);$writer.Write([uint32]$off);$off+=$b.Bytes.Length
  }
  foreach($b in $buffers){$writer.Write([byte[]]$b.Bytes)}
}finally{$writer.Dispose();$fs.Dispose()}
Write-Output $resolved