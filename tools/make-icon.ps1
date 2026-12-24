param([string]$Out)
# アイコン生成(app.ico を作り直すとき用)
Add-Type -AssemblyName System.Drawing
$pngs = foreach ($s in 16,24,32,48,64,256) {
  $b = [Drawing.Bitmap]::new($s,$s); $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode='AntiAlias'
  function Box($x,$y,$w,$h,$c){ $r=[Math]::Max(1,$s*0.07); $p=[Drawing.Drawing2D.GraphicsPath]::new()
    $X=$x*$s;$Y=$y*$s;$W=$w*$s;$H=$h*$s
    $p.AddArc($X,$Y,2*$r,2*$r,180,90);$p.AddArc($X+$W-2*$r,$Y,2*$r,2*$r,270,90);$p.AddArc($X+$W-2*$r,$Y+$H-2*$r,2*$r,2*$r,0,90);$p.AddArc($X,$Y+$H-2*$r,2*$r,2*$r,90,90);$p.CloseFigure()
    $g.FillPath([Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($c)),$p) }
  Box 0.04 0.10 0.56 0.37 '#6CB6FF'; Box 0.66 0.10 0.30 0.37 '#FFC46C'
  Box 0.04 0.53 0.30 0.37 '#7BD8A8'; Box 0.40 0.53 0.56 0.37 '#E98BA8'
  $m=[IO.MemoryStream]::new(); $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); ,@($s,$m.ToArray())
}
$f=[IO.BinaryWriter]::new([IO.File]::Create($Out)); $f.Write([uint16]0);$f.Write([uint16]1);$f.Write([uint16]$pngs.Count)
$o=6+16*$pngs.Count
foreach($p in $pngs){ $d=[byte]($p[0]%256); $f.Write($d);$f.Write($d);$f.Write([uint16]0);$f.Write([uint16]1);$f.Write([uint16]32);$f.Write([uint32]$p[1].Length);$f.Write([uint32]$o); $o+=$p[1].Length }
foreach($p in $pngs){ $f.Write([byte[]]$p[1]) }; $f.Close()
