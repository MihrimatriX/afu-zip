# Windows 11'in ilk açılan sağ tık menüsü için paketi (AfuZip.ContextMenu.msix) üretir; imzalamaz. Paketin içinde
# program yoktur, kurulu uygulama klasörüne bağlanır. Üretilen dosyanın yolunu döndürür.
#
# Publisher hem imzalayan sertifikanın konusuyla hem de AfuZip.ShellExtension.dll'e gömülü olanla aynı olmalı
# (build-shell.ps1 -Publisher; varsayılanı "CN=AFU Zip").
param(
  [Parameter(Mandatory)] [ValidateSet('x64', 'ARM64')] [string] $Platform,
  [Parameter(Mandatory)] [string] $Out,
  [string] $Version = '0.0.0',
  [string] $Publisher = 'CN=AFU Zip'
)
$ErrorActionPreference = 'Stop'
$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" |
  Sort-Object FullName -Descending | Select-Object -First 1
if (-not $kit) { throw "Windows SDK (makeappx) bulunamadı" }

$stage = Join-Path (Split-Path $PSScriptRoot) "artifacts/menu-$Platform"
Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage, $Out | Out-Null
Copy-Item -Recurse (Join-Path $PSScriptRoot 'sparse/Assets') $stage

# Paket sürümü dört parçalı ve yalnızca sayı: "0.7.0-beta" → "0.7.0.0".
$numbers = @(($Version -replace '[^0-9.].*$', '').Split('.') | Where-Object { $_ -ne '' })
while ($numbers.Count -lt 4) { $numbers += '0' }
$manifest = Get-Content (Join-Path $PSScriptRoot 'sparse/AppxManifest.xml') -Raw -Encoding UTF8
$manifest = $manifest.Replace('$PUBLISHER$', [System.Security.SecurityElement]::Escape($Publisher))
$manifest = $manifest.Replace('$VERSION$', ($numbers[0..3] -join '.')).Replace('$ARCH$', $Platform.ToLowerInvariant())
[System.IO.File]::WriteAllText((Join-Path $stage 'AppxManifest.xml'), $manifest, [System.Text.UTF8Encoding]::new($false))

$msix = Join-Path $Out 'AfuZip.ContextMenu.msix'
# /nv: dış konumdaki dosyalar (DLL, exe) paketin içinde olmadığı için içerik doğrulaması atlanır.
& $kit.FullName pack /d $stage /p $msix /nv /o | Out-Host
if ($LASTEXITCODE) { throw "makeappx başarısız" }
$msix
