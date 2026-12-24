# Draw a small, original mountain-and-pine emblem at each Windows icon size.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$root=Split-Path -Parent $PSScriptRoot
function New-IconColor([string] $Rgb){
    return [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml($Rgb))
}
function New-IconImage([int] $Size){
    $bmp=[System.Drawing.Bitmap]::new($Size,$Size,[System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $dc=[System.Drawing.Graphics]::FromImage($bmp)
    $dc.SmoothingMode=[System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $dc.ScaleTransform($Size/256.0,$Size/256.0)
    $ink=New-IconColor '#102021'
    $gold=New-IconColor '#FFBD59'
    $cream=New-IconColor '#FFE9A8'
    $blue=New-IconColor '#365B59'
    $outer=[System.Drawing.Drawing2D.GraphicsPath]::new()
    $outer.AddArc(6,6,82,82,180,90)
    $outer.AddArc(168,6,82,82,270,90)
    $outer.AddArc(168,168,82,82,0,90)
    $outer.AddArc(6,168,82,82,90,90)
    $outer.CloseFigure()
    $dc.FillPath($gold,$outer)
    $dc.SetClip($outer)
    $dc.FillEllipse($cream,108,36,112,112)
    function Add-IconShape([System.Drawing.Brush]$Brush,[int[]]$Coords){
        $points=for($i=0;$i -lt $Coords.Length;$i+=2){[System.Drawing.Point]::new($Coords[$i],$Coords[$i+1])}
        $dc.FillPolygon($Brush,[System.Drawing.Point[]]$points)
    }
    Add-IconShape $blue @(0,128,40,113,77,142,143,86,179,124,212,109,260,150,260,260,0,260)
    Add-IconShape $ink @(0,170,41,152,82,165,146,188,204,158,260,171,260,260,0,260)
    Add-IconShape $ink @(79,25,40,98,55,93,23,143,43,138,14,185,145,185,115,138,135,143,102,93,119,98)
    Add-IconShape $ink @(183,87,159,135,167,133,144,174,222,174,199,133,206,135)
    if($Size -ge 32){Add-IconShape $gold @(115,206,177,206,162,217,107,217,95,228,77,228)}
    $dc.Dispose()
    foreach($brush in @($ink,$gold,$cream,$blue,$outer)){$brush.Dispose()}
    $ms=[System.IO.MemoryStream]::new()
    $bmp.Save($ms,[System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose();$bytes=$ms.ToArray();$ms.Dispose()
    return ,$bytes
}
$all=[ordered]@{}
foreach($size in 16,24,32,40,48,64,96,128,256){$all[[string]$size]=New-IconImage $size}
$dir=Join-Path $root 'State\Build'
[IO.Directory]::CreateDirectory($dir)|Out-Null
[IO.File]::WriteAllBytes((Join-Path $dir 'icon.png'),$all['256'])
$writer=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $dir 'launcher.ico')))
try{
    $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$all.Count)
    $cursor=6+16*$all.Count
    foreach($s in $all.Keys){
        $writer.Write([byte]([int]$s%256));$writer.Write([byte]([int]$s%256))
        $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]32)
        $writer.Write([uint32]$all[$s].Length);$writer.Write([uint32]$cursor)
        $cursor+=$all[$s].Length
    }
    foreach($s in $all.Keys){$writer.Write([byte[]]$all[$s])}
}finally{$writer.Dispose()}
