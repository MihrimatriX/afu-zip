# AFU Zip Explorer eklentisini derler ve uygulama klasörüne koyar; sertifika verilirse Windows 11 yeni menüsü için
# sparse paketi (AfuZip.ContextMenu.msix) de üretip imzalar. İmzasız paket kurulamadığı için sertifikasız
# derlemede yalnızca DLL konur: klasik menüde dinamik başlıklar çalışır, yeni menü atlanır.
#
#   ./tools/build-shell.ps1 -Platform x64 -Out publish/AfuZip -Version 0.7.0
#   ./tools/build-shell.ps1 -Platform x64 -Out publish/AfuZip -Version 0.7.0 -Publisher "CN=..." -Certificate imza.pfx -Password ...
#   ./tools/build-shell.ps1 -Platform x64 -Out publish/AfuZip -Version 0.7.0 -Publisher "CN=..." -PackOnly   # imzayı dış servis atar
param(
  [Parameter(Mandatory)] [ValidateSet('x64', 'ARM64')] [string] $Platform,
  [Parameter(Mandatory)] [string] $Out,
  [string] $Version = '0.0.0',
  [string] $Publisher = 'CN=AFU Zip',
  [string] $Certificate,
  [string] $Password,
  [switch] $PackOnly
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$build = Join-Path $root "artifacts/shell-$Platform"

# PATH'te yoksa Visual Studio'nun kendi CMake'i ("C++ CMake tools for Windows" bileşeni).
$cmake = (Get-Command cmake -ErrorAction SilentlyContinue).Source
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not $cmake -and (Test-Path $vswhere)) {
  $cmake = & $vswhere -latest -products * -find 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe' | Select-Object -First 1
}
if (-not $cmake) { throw "CMake yok; Explorer eklentisi derlenemez. Kurun: winget install Kitware.CMake" }

New-Item -ItemType Directory -Force $Out | Out-Null

& $cmake -S (Join-Path $root 'src/AfuZip.ShellExtension') -B $build -A $Platform "-DAFUZIP_PUBLISHER=$Publisher"
if ($LASTEXITCODE) { throw "cmake yapılandırması başarısız" }
& $cmake --build $build --config Release
if ($LASTEXITCODE) { throw "Eklenti derlenemedi" }
Copy-Item (Join-Path $build 'Release/AfuZip.ShellExtension.dll') $Out -Force
Write-Host "Eklenti: $(Join-Path $Out 'AfuZip.ShellExtension.dll')"

if (-not $Certificate -and -not $PackOnly) { return }

# --- Windows 11 menü paketi (sparse) ---------------------------------------------------------------------------
$msix = & (Join-Path $PSScriptRoot 'pack-menu.ps1') -Platform $Platform -Out $Out -Version $Version -Publisher $Publisher
if ($PackOnly) {
  Write-Host "İmzasız sparse paket (imza servisine gidecek): $msix"
  return
}
$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" |
  Sort-Object FullName -Descending | Select-Object -First 1
& $kit.FullName sign /fd SHA256 /f $Certificate /p $Password $msix
if ($LASTEXITCODE) { throw "signtool başarısız" }
Write-Host "Sparse paket: $msix ($Publisher)"
