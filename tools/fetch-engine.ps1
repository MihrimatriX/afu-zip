# AFU Zip'in arşiv motorlarını indirir. İkisi de pakete girer; kullanıcının 7-Zip ya da 7-Zip ZS kurması gerekmez.
#
#   7z.dll     Resmî 7-Zip. Arşivleri bu açar: güvenlik düzeltmeleri önce buraya gelir.
#   7z-zs.dll  7-Zip ZS. Resmî sürümün yazamadığı yöntemler: Zstandard, Brotli, LZ4, LZ5, Lizard, Fast LZMA2, tar.zst.
#
# Paketler SHA-256 ile sabitlenmiştir; sürüm yükseltirken adres ve hash birlikte değişir. Paketler çalıştırılmaz, yalnızca
# açılır: önce Windows'un kendi tar.exe'siyle. tar, ARM64 paketindeki DLL'i çözemez (CRC hatası verir); o zaman kurulu
# 7z.exe kullanılır (GitHub Actions imajında var).
#
#   ./tools/fetch-engine.ps1                       # bu bilgisayarın mimarisi → artifacts/engine/x64
#   ./tools/fetch-engine.ps1 -Platform ARM64
#   ./tools/fetch-engine.ps1 -Platform x64 -Out publish/AfuZip
param(
  [ValidateSet('x64', 'ARM64')] [string] $Platform = $(if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'ARM64' } else { 'x64' }),
  [string] $Out
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # Windows PowerShell'de ilerleme çubuğu indirmeyi çok yavaşlatır

$arch = $Platform.ToLowerInvariant()
$root = Split-Path $PSScriptRoot
if (-not $Out) { $Out = Join-Path $root "artifacts/engine/$arch" }

$engines = @(
  @{
    Name = '7-Zip 26.06'
    Url = "https://github.com/ip7z/7zip/releases/download/26.06/7z2606-$arch.exe"
    Hash = @{
      x64   = '9b697f65ecc2d9b0152f5ee96d72dde522a7827690349d9307935dacf40f42ec'
      arm64 = '036a00d478ef81f4b4b85fb37b0f934d558341f3f51aa7d36d2a26454740e625'
    }
    Dll = '7z.dll'
    License = '7-Zip-License.txt'
  },
  @{
    Name = '7-Zip ZS 26.05-v1.5.7-R1'
    Url = "https://github.com/mcmilk/7-Zip-zstd/releases/download/v26.05-v1.5.7-R1/7z26.05-zstd-$arch.exe"
    Hash = @{
      x64   = '430e398037520a52a35dedf45472eb3ea62073b7bf53bfdd37d2b663f50f5530'
      arm64 = 'e28445094c97327c3e4a0734dc1f04176e24612b5f84d8032aa269c8934720e9'
    }
    Dll = '7z-zs.dll'
    License = '7-Zip-ZS-License.txt'
  }
)

function Expand-Package([string] $Package, [string] $Destination) {
  $files = '7z.dll', 'License.txt'
  $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
  if (Test-Path $tar) {
    & $tar -xf $Package -C $Destination $files
    if ($LASTEXITCODE -eq 0) { return }
    # Yarım ya da bozuk açılmış dosya pakete girmesin.
    foreach ($file in $files) { Remove-Item (Join-Path $Destination $file) -ErrorAction SilentlyContinue }
  }

  $sevenZip = (Get-Command 7z -ErrorAction SilentlyContinue).Source
  if (-not $sevenZip) { $sevenZip = Join-Path $env:ProgramFiles '7-Zip\7z.exe' }
  if (-not (Test-Path $sevenZip)) { throw "$(Split-Path $Package -Leaf) tar ile açılamadı; bu paket için 7z.exe gerekir (7-Zip kurun)." }
  & $sevenZip e $Package "-o$Destination" $files -y | Out-Null
  if ($LASTEXITCODE) { throw "$(Split-Path $Package -Leaf) açılamadı (7z çıkış kodu $LASTEXITCODE)" }
}

New-Item -ItemType Directory -Force $Out | Out-Null

foreach ($engine in $engines) {
  $name = Split-Path $engine.Url -Leaf
  $work = Join-Path $root "artifacts/engine-cache/$([IO.Path]::GetFileNameWithoutExtension($name))"
  $package = Join-Path $work $name
  New-Item -ItemType Directory -Force $work | Out-Null
  if (-not (Test-Path $package)) { Invoke-WebRequest $engine.Url -OutFile $package -UseBasicParsing }

  $expected = $engine.Hash[$arch]
  $actual = (Get-FileHash $package -Algorithm SHA256).Hash
  if ($actual -ne $expected) {
    Remove-Item $package
    throw "$name SHA-256 uyuşmuyor: beklenen $expected, gelen $actual"
  }

  Expand-Package $package $work

  Copy-Item (Join-Path $work '7z.dll') (Join-Path $Out $engine.Dll) -Force
  Copy-Item (Join-Path $work 'License.txt') (Join-Path $Out $engine.License) -Force
  Write-Host "$($engine.Name) ($arch): $(Join-Path $Out $engine.Dll)"
}

# ZPAQ motoru (zpaqfranz 67.1, MIT): x64 ikilisi Windows 11 ARM64'te de Prism ile sorunsuz çalışır.
$zpaq = @{
  Name = 'zpaqfranz 67.1'
  Url  = 'https://github.com/fcorbelli/zpaqfranz/releases/download/67.1/zpaqfranz.exe'
  Hash = 'bf8327c7db23020a0edbd3082ba5a4d6d4a1e239e7b1bf48899b44d625df6c6f'
  Exe  = 'zpaqfranz.exe'
}
$zpaqWork = Join-Path $root 'artifacts/engine-cache/zpaqfranz-67.1'
$zpaqFile = Join-Path $zpaqWork $zpaq.Exe
New-Item -ItemType Directory -Force $zpaqWork | Out-Null
if (-not (Test-Path $zpaqFile)) { Invoke-WebRequest $zpaq.Url -OutFile $zpaqFile -UseBasicParsing }
$zpaqActual = (Get-FileHash $zpaqFile -Algorithm SHA256).Hash
if ($zpaqActual -ne $zpaq.Hash) {
  Remove-Item $zpaqFile
  throw "$($zpaq.Exe) SHA-256 uyuşmuyor: beklenen $($zpaq.Hash), gelen $zpaqActual"
}
Copy-Item $zpaqFile (Join-Path $Out $zpaq.Exe) -Force
Write-Host "$($zpaq.Name) ($arch): $(Join-Path $Out $zpaq.Exe)"
