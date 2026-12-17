param(
    [string]$ProjectRoot = (Split-Path $PSScriptRoot -Parent),
    [switch]$TrayOnly,
    [string]$BrandSource
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$source = if($BrandSource){$BrandSource}else{Join-Path $ProjectRoot 'assets\brand\Lethen.Final.original.svg'}
[xml]$svg = Get-Content -LiteralPath $source -Raw
$markNode = $svg.SelectSingleNode("//*[local-name()='path' and @id='Logo']")
$textNode = $svg.SelectSingleNode("//*[local-name()='path' and @id='Text']")
if (-not $markNode -or -not $textNode) { throw 'Expected Logo and Text paths are missing.' }
$mark = [Windows.Media.Geometry]::Parse('F1 '+$markNode.d)
$wordmark = [Windows.Media.Geometry]::Parse('F1 '+$markNode.d+' '+$textNode.d)
$assets = Join-Path $ProjectRoot 'src\Lethen.App\Assets'
$resources = Join-Path $ProjectRoot 'src\Lethen.App\Resources'
[IO.Directory]::CreateDirectory($assets) | Out-Null
$utf8 = [Text.UTF8Encoding]::new($false)
$escapedMark = [Security.SecurityElement]::Escape('F1 '+$markNode.d)
$escapedWord = [Security.SecurityElement]::Escape('F1 '+$markNode.d+' '+$textNode.d)
$xaml = '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"><Geometry x:Key="BrandMark">'+$escapedMark+'</Geometry><Geometry x:Key="BrandWordmark">'+$escapedWord+'</Geometry></ResourceDictionary>'
if(-not $TrayOnly){[IO.File]::WriteAllText((Join-Path $resources 'Brand.xaml'),$xaml,$utf8)}
function Render-Png([int]$size,[bool]$tray=$false) {
    $visual=[Windows.Media.DrawingVisual]::new()
    $dc=$visual.RenderOpen()
    $bg=[Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#315FD6'))
    if(-not $tray){$dc.DrawRoundedRectangle($bg,$null,[Windows.Rect]::new(0,0,$size,$size),($size*0.22),($size*0.22))}
    $bounds=$mark.Bounds
    $fill=if($tray){.96}else{.70}
    $scale=[Math]::Min($size*$fill/$bounds.Width,$size*$fill/$bounds.Height)
    $matrix=[Windows.Media.Matrix]::new($scale,0,0,$scale,($size-$bounds.Width*$scale)/2-$bounds.X*$scale,($size-$bounds.Height*$scale)/2-$bounds.Y*$scale)
    $dc.PushTransform([Windows.Media.MatrixTransform]::new($matrix))
    $dc.DrawGeometry([Windows.Media.Brushes]::White,$null,$mark)
    $dc.Pop()
    $dc.Close()
    $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $memory=[IO.MemoryStream]::new()
    $encoder.Save($memory)
    $bytes=$memory.ToArray()
    $memory.Dispose()
    return ,$bytes
}
function Write-Icon([string]$file,[bool]$tray) {
$sizes=@(16,20,24,32,40,48,64,128,256)
$frames=@()
foreach($size in $sizes) { $frames+= ,(Render-Png $size $tray) }
$stream=[IO.File]::Create((Join-Path $assets $file))
$writer=[IO.BinaryWriter]::new($stream)
try {
 $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
 $offset=6+16*$sizes.Count
 for($i=0;$i -lt $sizes.Count;$i++) {
  $dimension=if($sizes[$i] -eq 256){0}else{$sizes[$i]}
  $writer.Write([byte]$dimension);$writer.Write([byte]$dimension);$writer.Write([byte]0);$writer.Write([byte]0)
  $writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([uint32]$frames[$i].Length);$writer.Write([uint32]$offset)
  $offset+=$frames[$i].Length
 }
 foreach($bytes in $frames) { $writer.Write([byte[]]$bytes) }
} finally { $writer.Dispose(); $stream.Dispose() }

}
if(-not $TrayOnly){Write-Icon 'Lethen.ico' $false}
Write-Icon 'Tray.ico' $true
if(-not $TrayOnly){[IO.File]::WriteAllBytes((Join-Path $assets 'Lethen.preview.png'), (Render-Png 256))}
[IO.File]::WriteAllBytes((Join-Path $assets 'Tray.preview.png'), (Render-Png 256 $true))

