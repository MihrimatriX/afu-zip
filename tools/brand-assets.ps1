# AFU Zip'in simgelerini çizer: uygulama simgesi, arşiv dosyası simgesi, Windows 11 menü paketinin logoları ve sitenin
# bağlantı önizlemesi (docs/assets/og.png; docs/assets/screens/arsiv-acik.png yenilenince bu da yenilenmeli).
# Ölçüler docs/assets/logo.svg ile aynıdır (96'lık kutu); biri değişirse öbürü de değişmeli. Kurallar: docs/KIMLIK.md.
#
# 24 piksele kadar olan boylar küçültme değil ayrı çizimdir: dişler o boyda lekeye dönüşür, bu yüzden yalnızca
# kutu, açıklık ve sürgü kalır.
#
#   ./tools/brand-assets.ps1                 # Windows PowerShell 5.1 (WPF ile çizer)
#   ./tools/brand-assets.ps1 -Preview x.png  # yalnızca önizleme
param([string] $Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$root = Split-Path $PSScriptRoot

function Brush([string] $hex) { $b = [Windows.Media.BrushConverter]::new().ConvertFromString($hex); $b.Freeze(); $b }
$cobalt = Brush '#2457E6'; $cobaltDeep = Brush '#1B45BD'; $paper = Brush '#F4F7FF'; $brass = Brush '#E2AE4A'; $glow = Brush '#F6D58C'; $edge = Brush '#B7C4E4'

function Pen($brush, [double] $width) { $p = [Windows.Media.Pen]::new($brush, $width); $p.LineJoin = 'Round'; $p }
function Path([string] $data) { [Windows.Media.Geometry]::Parse($data) }
function Rounded($dc, $brush, $pen, $x, $y, $w, $h, $r) { $dc.DrawRoundedRectangle($brush, $pen, [Windows.Rect]::new($x, $y, $w, $h), $r, $r) }

# --- Uygulama simgesi ---------------------------------------------------------------------------------------------
function Draw-App($dc, [int] $size) {
  if ($size -le 24) { Draw-AppSmall $dc $size; return }
  $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 96, $size / 96))
  $box = [Windows.Media.RectangleGeometry]::new([Windows.Rect]::new(4, 4, 88, 88), 22, 22)
  $dc.DrawGeometry($cobalt, $null, $box)
  $dc.PushClip($box)
  $dc.DrawGeometry($paper, $null, (Path 'M48,42 L15,102 H81 Z'))
  # Açılan kenarlardaki dişler, kenara dik.
  foreach ($side in -1, 1) {
    $first = if ($side -lt 0) { 20 } else { 26 }
    for ($t = $first; $t -lt 76; $t += 12) {
      $x = 48 + $side * 0.482 * $t; $y = 42 + 0.876 * $t
      $dc.PushTransform([Windows.Media.RotateTransform]::new(-28.8 * $side, $x, $y))
      Rounded $dc $brass $null ($x - 7) ($y - 3.5) 14 7 2
      $dc.Pop()
    }
  }
  # Kapalı dişler: birbirine geçmiş.
  Rounded $dc $brass $null 35 9 15 7 2
  Rounded $dc $brass $null 46 17.5 15 7 2
  Rounded $dc $brass $null 35 26 15 7 2
  # Sürgü ve çekme ucu; çevresindeki kobalt çizgi onları dişlerden ayırır.
  $gap = Pen $cobalt 3
  $dc.DrawGeometry($glow, $gap, (Path 'M36,34 H60 A3,3 0 0 1 63,37.6 L59.4,53.6 A3,3 0 0 1 56.5,56 H39.5 A3,3 0 0 1 36.6,53.6 L33,37.6 A3,3 0 0 1 36,34 Z'))
  Rounded $dc $brass $gap 41 50 14 32 7
  Rounded $dc $cobalt $null 45.5 60 5 14 2.5
  $dc.Pop(); $dc.Pop()
}

function Draw-AppSmall($dc, [int] $size) {
  $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 16, $size / 16))
  $box = [Windows.Media.RectangleGeometry]::new([Windows.Rect]::new(0, 0, 16, 16), 3.5, 3.5)
  $dc.DrawGeometry($cobalt, $null, $box)
  $dc.PushClip($box)
  $dc.DrawGeometry($paper, $null, (Path 'M8,7 L3.5,16 H12.5 Z'))
  $dc.DrawGeometry($null, (Pen $brass 1.5), (Path 'M7.6,7 L2.9,16.5 M8.4,7 L13.1,16.5'))
  $dc.DrawRectangle($brass, $null, [Windows.Rect]::new(7, 1, 2, 4))
  Rounded $dc $glow $null 5 5 6 4 1
  $dc.Pop(); $dc.Pop()
}

# --- Arşiv dosyası simgesi: ortasından fermuarlı bir sayfa --------------------------------------------------------
function Draw-File($dc, [int] $size, [bool] $small = $size -le 24) {
  if ($small) {
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 16, $size / 16))
    $dc.DrawGeometry($paper, (Pen $edge 1), (Path 'M2.5,0.5 H10 L13.5,4 V15.5 H2.5 Z'))
    $dc.DrawRectangle($cobalt, $null, [Windows.Rect]::new(5, 1, 5, 14))
    foreach ($y in 1, 5, 13) { $dc.DrawRectangle($brass, $null, [Windows.Rect]::new(6, $y, 2, 2)) }
    foreach ($y in 3, 11) { $dc.DrawRectangle($brass, $null, [Windows.Rect]::new(7, $y, 2, 2)) }
    Rounded $dc $glow $null 5.5 7 4 5 1
    $dc.Pop(); return
  }
  $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 96, $size / 96))
  $page = Path 'M20,4 H60 L82,26 V86 A6,6 0 0 1 76,92 H20 A6,6 0 0 1 14,86 V10 A6,6 0 0 1 20,4 Z'
  $dc.DrawGeometry($paper, (Pen $edge 2.5), $page)
  $dc.PushClip($page)
  $dc.DrawRectangle($cobalt, $null, [Windows.Rect]::new(30, 0, 26, 96))
  for ($i = 0; $i -lt 12; $i++) { Rounded $dc $brass $null $(if ($i % 2) { 41 } else { 33 }) (6 + $i * 7.6) 12 5.4 1.5 }
  $gap = Pen $cobalt 3
  $dc.DrawGeometry($glow, $gap, (Path 'M33,40 H53 A3,3 0 0 1 56,43.6 L53,57 A3,3 0 0 1 50,59 H36 A3,3 0 0 1 33,57 L30,43.6 A3,3 0 0 1 33,40 Z'))
  Rounded $dc $brass $gap 37 54 12 26 6
  Rounded $dc $cobalt $null 41 62 4 11 2
  $dc.Pop()
  $dc.DrawGeometry($edge, $null, (Path 'M60,4 L82,26 H64 A4,4 0 0 1 60,22 Z'))
  $dc.Pop()
}

function Render([scriptblock] $draw, [int] $size) {
  $visual = [Windows.Media.DrawingVisual]::new()
  $dc = $visual.RenderOpen()
  & $draw $dc $size
  $dc.Close()
  $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
  $bitmap.Render($visual)
  $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
  $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
  $stream = [IO.MemoryStream]::new()
  $encoder.Save($stream)
  , $stream.ToArray()
}

function Save-Ico([scriptblock] $draw, [string] $path) {
  $sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
  $images = @{}; foreach ($size in $sizes) { $images[$size] = Render $draw $size }
  $stream = [IO.File]::Create($path); $writer = [IO.BinaryWriter]::new($stream)
  $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
  $offset = 6 + 16 * $sizes.Count
  foreach ($size in $sizes) {
    $edge = if ($size -eq 256) { 0 } else { $size }
    $writer.Write([byte]$edge); $writer.Write([byte]$edge); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$images[$size].Length); $writer.Write([uint32]$offset)
    $offset += $images[$size].Length
  }
  foreach ($size in $sizes) { $writer.Write([byte[]]$images[$size]) }
  $writer.Close()
}

$app = { param($dc, $size) Draw-App $dc $size }
$file = { param($dc, $size) Draw-File $dc $size }

if ($Preview) {
  # Boylar açık ve koyu zeminde yan yana; küçükler ayrıca 6 kat büyütülmüş.
  $visual = [Windows.Media.DrawingVisual]::new(); $dc = $visual.RenderOpen()
  $dc.DrawRectangle((Brush '#F3F3F3'), $null, [Windows.Rect]::new(0, 0, 900, 300)); $dc.DrawRectangle((Brush '#202020'), $null, [Windows.Rect]::new(0, 300, 900, 300))
  $row = 0
  foreach ($top in 0, 300) {
    $y = $top + 12
    foreach ($draw in $app, $file) {
      $x = 12
      foreach ($size in 16, 20, 24, 32, 48, 128) {
        $image = [Windows.Media.Imaging.BitmapFrame]::Create([IO.MemoryStream]::new((Render $draw $size)))
        $dc.DrawImage($image, [Windows.Rect]::new($x, $y, $size, $size)); $x += $size + 14
      }
      foreach ($size in 16, 24, 32) {
        $image = [Windows.Media.Imaging.BitmapFrame]::Create([IO.MemoryStream]::new((Render $draw $size)))
        $group = [Windows.Media.DrawingGroup]::new(); [Windows.Media.RenderOptions]::SetBitmapScalingMode($group, 'NearestNeighbor')
        $group.Children.Add([Windows.Media.ImageDrawing]::new($image, [Windows.Rect]::new($x, $y, 128, 128))); $dc.DrawDrawing($group); $x += 142
      }
      $y += 142
    }
  }
  $dc.Close()
  $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new(900, 600, 96, 96, [Windows.Media.PixelFormats]::Pbgra32); $bitmap.Render($visual)
  $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new(); $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
  $stream = [IO.File]::Create($Preview); $encoder.Save($stream); $stream.Close()
  return
}

# --- Bağlantı önizlemesi (docs/assets/og.png): logo, slogan ve arşiv penceresinin gerçek görüntüsü -----------------
function Draw-Og($dc, [string] $screenshot, [string] $fonts) {
  $ink = Brush '#18212B'; $muted = Brush '#566474'
  # Değişken yazı tipini WPF en küçük optik boyunun adıyla tanır.
  $display = [Windows.Media.Fonts]::GetFontFamilies($fonts.TrimEnd('\') + '\') | Where-Object Source -like '*#Bricolage Grotesque*' | Select-Object -First 1
  if (-not $display) { throw "Yazı tipi bulunamadı: $fonts" }
  function Text([string] $text, $family, [double] $size, $weight, $brush, [double] $x, [double] $y) {
    $face = [Windows.Media.Typeface]::new($family, [Windows.FontStyles]::Normal, $weight, [Windows.FontStretches]::Normal)
    $dc.DrawText([Windows.Media.FormattedText]::new($text, [Globalization.CultureInfo]::GetCultureInfo('tr-TR'), 'LeftToRight', $face, $size, $brush, 1.0), [Windows.Point]::new($x, $y))
  }
  $dc.DrawRectangle((Brush '#E2E8F4'), $null, [Windows.Rect]::new(0, 0, 1200, 630))
  $dc.PushTransform([Windows.Media.TranslateTransform]::new(60, 44)); Draw-App $dc 60; $dc.Pop()
  Text 'AFU Zip' $display 36 'Bold' $ink 136 51
  Text 'Aç, çıkar, sıkıştır.' $display 76 'Bold' $ink 56 118
  Text 'Windows için sade ve güçlü arşiv programı. Gereken her şey içinde.' ([Windows.Media.FontFamily]::new('Segoe UI')) 25 'Normal' $muted 60 222
  $image = [Windows.Media.Imaging.BitmapFrame]::Create([Uri]$screenshot, 'None', 'OnLoad')
  $frame = [Windows.Media.RectangleGeometry]::new([Windows.Rect]::new(60, 290, 1080, 1080 * $image.PixelHeight / $image.PixelWidth), 12, 12)
  $dc.DrawGeometry($null, (Pen $edge 2), $frame)
  $dc.PushClip($frame); $dc.DrawImage($image, $frame.Rect); $dc.Pop()
}
$shot = Join-Path $root 'docs/assets/screens/arsiv-acik.png'
if (Test-Path $shot) {
  $visual = [Windows.Media.DrawingVisual]::new(); $dc = $visual.RenderOpen()
  Draw-Og $dc $shot (Join-Path $root 'src\AfuZip.App\Assets\Fonts')
  $dc.Close()
  $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new(1200, 630, 96, 96, [Windows.Media.PixelFormats]::Pbgra32); $bitmap.Render($visual)
  $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new(); $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
  $stream = [IO.File]::Create((Join-Path $root 'docs/assets/og.png')); $encoder.Save($stream); $stream.Close()
}

$assets = Join-Path $root 'src/AfuZip.App/Assets'
Save-Ico $app (Join-Path $assets 'AfuZip.ico')
Save-Ico $file (Join-Path $assets 'Arsiv.ico')
[IO.File]::WriteAllBytes((Join-Path $assets 'AfuZip.png'), (Render $app 256))
[IO.File]::WriteAllBytes((Join-Path $assets 'Arsiv.png'), (Render $file 128))
# Başlık çubuğu ve sekmeler için küçük çizimlerin büyük boyu: 16 piksele inince de okunur.
[IO.File]::WriteAllBytes((Join-Path $assets 'Arsiv-kucuk.png'), (Render { param($dc, $size) Draw-File $dc $size $true } 48))
[IO.File]::WriteAllBytes((Join-Path $assets 'AfuZip-kucuk.png'), (Render { param($dc, $size) Draw-AppSmall $dc $size } 48))
$sparse = Join-Path $root 'tools/sparse/Assets'
[IO.File]::WriteAllBytes((Join-Path $sparse 'Square150x150Logo.png'), (Render $app 150))
[IO.File]::WriteAllBytes((Join-Path $sparse 'Square44x44Logo.png'), (Render $app 44))
[IO.File]::WriteAllBytes((Join-Path $sparse 'StoreLogo.png'), (Render $app 50))
Write-Host "Simgeler yazıldı: $assets, $sparse"
