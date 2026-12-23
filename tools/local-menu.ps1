# AFU Zip'i Windows 11'in ilk açılan sağ tık menüsüne ekler; YALNIZCA BU BİLGİSAYARDA. Dağıtılan sürüm böyle
# imzalanmaz (SIGNING.md).
#
#   ./tools/local-menu.ps1                 # ekle (yönetici onayı ister)
#   ./tools/local-menu.ps1 -Remove         # geri al
#   ./tools/local-menu.ps1 -PrepareOnly    # yalnızca paketi üretip imzala; bilgisayarda bir şey değişmez
#
# Yaptıkları: bir sertifika üretir, menü paketini onunla imzalar ve özel anahtarı hemen siler (o sertifikayla bir daha
# hiçbir şey imzalanamaz). Sonra sertifikayı LocalMachine\TrustedPeople deposuna koyar: Windows onu yalnızca uygulama
# paketi kurarken tanır, web siteleri ya da başka programlar için geçerli olmaz.
param(
  [string] $App = (Join-Path $env:LOCALAPPDATA 'Programs\AFU Zip'),
  [switch] $PrepareOnly,
  [switch] $Remove
)
$ErrorActionPreference = 'Stop'
$subject = 'CN=AFU Zip'
$friendly = 'AFU Zip (bu bilgisayar)'
$exe = Join-Path $App 'AfuZip.exe'
if (-not (Test-Path $exe) -or -not (Test-Path (Join-Path $App 'AfuZip.ShellExtension.dll'))) { throw "AFU Zip bu klasörde kurulu değil: $App" }

function Invoke-Elevated([string[]] $Arguments) {
  $p = Start-Process certutil.exe -ArgumentList $Arguments -Verb RunAs -WindowStyle Hidden -PassThru -Wait
  if ($p.ExitCode) { throw "certutil çıkış kodu $($p.ExitCode)" }
}
function Register-Menu {
  $p = Start-Process $exe -ArgumentList '--register' -PassThru -Wait
  if ($p.ExitCode) { throw "Menü kaydı çıkış kodu $($p.ExitCode)" }
}
function Get-Trusted { Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object { $_.Subject -eq $subject -and $_.Issuer -eq $subject } }

if ($Remove) {
  Get-AppxPackage AfuZip.ContextMenu | Remove-AppxPackage
  Remove-Item (Join-Path $App 'AfuZip.ContextMenu.msix') -ErrorAction SilentlyContinue
  foreach ($old in Get-Trusted) { Invoke-Elevated '-delstore', 'TrustedPeople', $old.Thumbprint }
  Register-Menu
  Write-Host 'Geri alındı; AFU Zip yine "Daha fazla seçenek göster" altında.'
  return
}

$work = Join-Path (Split-Path $PSScriptRoot) 'artifacts/local-menu'
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
$platform = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'ARM64' } else { 'x64' }
$version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''
$msix = & (Join-Path $PSScriptRoot 'pack-menu.ps1') -Platform $platform -Out $work -Version $version -Publisher $subject
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" | Sort-Object FullName -Descending | Select-Object -First 1

$cert = New-SelfSignedCertificate -Type Custom -Subject $subject -FriendlyName $friendly -KeyUsage DigitalSignature `
  -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(10) -CertStoreLocation 'Cert:\CurrentUser\My' `
  -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
try {
  $cer = Join-Path $work 'AfuZip.cer'
  Export-Certificate -Cert $cert -FilePath $cer | Out-Null
  & $signtool.FullName sign /fd SHA256 /s My /sha1 $cert.Thumbprint $msix | Out-Host
  if ($LASTEXITCODE) { throw 'signtool başarısız' }
}
finally { Remove-Item "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey }
Write-Host "İmzalı paket: $msix"
if ($PrepareOnly) { return }

$previous = @(Get-Trusted)
Invoke-Elevated '-addstore', 'TrustedPeople', "`"$cer`""
if (-not (Get-Trusted | Where-Object Thumbprint -eq $cert.Thumbprint)) { throw 'Sertifika eklenmedi; menü değişmedi.' }
Copy-Item $msix $App -Force
Register-Menu
$package = Get-AppxPackage AfuZip.ContextMenu
if (-not $package) { throw "Paket kurulamadı; ayrıntı: $env:LOCALAPPDATA\AfuZip\logs. Geri almak için: -Remove" }
foreach ($old in $previous) { Invoke-Elevated '-delstore', 'TrustedPeople', $old.Thumbprint }
Write-Host "AFU Zip ilk sağ tık menüsüne eklendi ($($package.Version)). Görünmüyorsa oturumu kapatıp açın."
