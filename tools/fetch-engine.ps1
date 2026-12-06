# Resmî 7-Zip paketinden 7z.dll'i ve lisans metnini uygulama klasörüne koyar. AFU Zip bu DLL'i kendi klasöründe
# bulur; kullanıcının ayrıca 7-Zip kurmasına gerek kalmaz. Paket SHA-256 ile sabitlenmiştir; sürüm yükseltirken
# $Version ve iki hash birlikte değişir. Paket çalıştırılmaz, yalnızca 7z.exe ile açılır.
#
#   ./tools/fetch-engine.ps1 -Platform x64 -Out publish/AfuZip
param(
  [Parameter(Mandatory)] [ValidateSet('x64', 'ARM64')] [string] $Platform,
  [Parameter(Mandatory)] [string] $Out
)
$ErrorActionPreference = 'Stop'
$Version = '26.06'
$Hashes = @{
  x64   = '9b697f65ecc2d9b0152f5ee96d72dde522a7827690349d9307935dacf40f42ec'
  arm64 = '036a00d478ef81f4b4b85fb37b0f934d558341f3f51aa7d36d2a26454740e625'
}

$arch = $Platform.ToLowerInvariant()
$name = "7z$($Version.Replace('.', ''))-$arch.exe"
$work = Join-Path (Split-Path $PSScriptRoot) "artifacts/engine-$arch"
New-Item -ItemType Directory -Force $work, $Out | Out-Null
$package = Join-Path $work $name

if (-not (Test-Path $package)) {
  Invoke-WebRequest "https://github.com/ip7z/7zip/releases/download/$Version/$name" -OutFile $package
}

$actual = (Get-FileHash $package -Algorithm SHA256).Hash
if ($actual -ne $Hashes[$arch]) {
  Remove-Item $package
  throw "$name SHA-256 uyuşmuyor: beklenen $($Hashes[$arch]), gelen $actual"
}

$sevenZip = (Get-Command 7z -ErrorAction SilentlyContinue).Source
if (-not $sevenZip) { $sevenZip = Join-Path $env:ProgramFiles '7-Zip\7z.exe' }
& $sevenZip e $package "-o$work" 7z.dll License.txt -y | Out-Null
if ($LASTEXITCODE) { throw "$name açılamadı" }

Copy-Item (Join-Path $work '7z.dll') $Out -Force
Copy-Item (Join-Path $work 'License.txt') (Join-Path $Out '7-Zip-License.txt') -Force
Write-Host "7-Zip $Version ($arch): $(Join-Path $Out '7z.dll')"
