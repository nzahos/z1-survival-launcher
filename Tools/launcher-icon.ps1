# Compile the supplied square app mark into native Windows icon frames.
# The launcher carries a play badge. The game window uses the plain mark.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$root=Split-Path -Parent $PSScriptRoot
$dir=Join-Path $root 'State\Build'
[void][IO.Directory]::CreateDirectory($dir)
$path=Join-Path $root 'Launcher\Brand\Mark.jpg'
if((Get-FileHash -LiteralPath $path).Hash -cne 'DF74B4AF7A1E0AB88DDB9477D28C8F0509DC1A3EDE3615FEACCF8913E448F26C'){throw 'Check the launcher mark'}
function New-IconFrame([int]$Size,[bool]$Badge){
    $bmp=[Drawing.Bitmap]::new($Size,$Size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $dc=[Drawing.Graphics]::FromImage($bmp)
    $ms=[IO.MemoryStream]::new()
    try{
        $dc.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $dc.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::Half
        $dc.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $dc.Clear([Drawing.Color]::FromArgb(10,10,11))
        $dc.DrawImage($mark,[Drawing.Rectangle]::new(0,0,$Size,$Size),0,0,250,250,[Drawing.GraphicsUnit]::Pixel)
        if($Badge){
            $span=[Math]::Max(5,[int]($Size*.245))
            $dc.TranslateTransform([single]($Size-$span),[single]($Size-$span))
            $dc.ScaleTransform([single]($span/100.0),[single]($span/100.0))
            $red=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(211,23,28))
            try{
                $dc.FillEllipse([Drawing.Brushes]::Black,-6,-6,112,112)
                $dc.FillEllipse($red,1,1,98,98)
                $dc.FillPolygon([Drawing.Brushes]::White,[Drawing.Point[]]@(
                    [Drawing.Point]::new(35,21),[Drawing.Point]::new(80,50),[Drawing.Point]::new(35,79)
                ))
            }finally{$red.Dispose()}
        }
        $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
        return ,$ms.ToArray()
    }finally{$ms.Dispose();$dc.Dispose();$bmp.Dispose()}
}
function Write-IconFrames([string]$Name,$all){
    $writer=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $dir $Name)))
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
}
$mark=[Drawing.Image]::FromFile($path)
try{
    if($mark.Width -ne 250 -or $mark.Height -ne 250){throw 'Unexpected launcher mark size'}
    $game=[ordered]@{};$app=[ordered]@{};$setup=[ordered]@{}
    foreach($size in 16,20,24,32,40,48,64,96,128,256){
        $game[[string]$size]=New-IconFrame $size $false
        $app[[string]$size]=New-IconFrame $size $true
        if($size -le 128){$setup[[string]$size]=$app[[string]$size]}
    }
    [IO.File]::WriteAllBytes((Join-Path $dir 'icon.png'),$app['256'])
    [IO.File]::WriteAllBytes((Join-Path $dir 'game-icon.png'),$game['256'])
    Write-IconFrames 'launcher.ico' $app
    Write-IconFrames 'game.ico' $game
    Write-IconFrames 'bootstrap.ico' $setup
}finally{$mark.Dispose()}
