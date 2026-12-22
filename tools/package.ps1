# AFU Zip'in dağıtılan paketini üretir: uygulama, arşiv motorları ve Explorer eklentisi tek klasörde; o klasörden
# taşınabilir zip ve kurulum programı. GitHub'daki paketler de (package.yml, release.yml) bu betikle yapılır.
#
#   ./tools/package.ps1                                 # x64, sürüm Directory.Build.props'tan
#   ./tools/package.ps1 -Platform ARM64
#   ./tools/package.ps1 -Version 0.8.0-dev.12
#   ./tools/package.ps1 -SkipShell -SkipInstaller       # yalnızca .NET SDK ile: eklentisiz zip
#
# Gerekenler: .NET 10 SDK, CMake ile MSVC (eklenti), Inno Setup 6 (kurulum programı). Eksik olan varsa durur; eksik
# paket ancak yukarıdaki anahtarlarla, bilerek yapılır.
param(
  [ValidateSet('x64', 'ARM64')] [string] $Platform = 'x64',
  [string] $Version,
  [switch] $SkipShell,
  [switch] $SkipInstaller
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # Windows PowerShell'de ilerleme çubuğu sıkıştırmayı yavaşlatır

$root = Split-Path $PSScriptRoot
$arch = $Platform.ToLowerInvariant()
$rid = "win-$arch"
$artifacts = Join-Path $root 'artifacts'
$app = Join-Path $artifacts "package/$rid/AfuZip"

if (-not $Version) {
  $Version = (Select-Xml -Path (Join-Path $root 'Directory.Build.props') -XPath '//Version').Node.InnerText
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Sürüm biçimi geçersiz: '$Version' (örnek: 0.8.0 ya da 0.8.0-dev.12)" }

# Uzun süren yayımlamadan önce bakılır.
if (-not $SkipInstaller) {
  $iscc = @(
    (Get-Command iscc -ErrorAction SilentlyContinue).Source
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
  ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
  if (-not $iscc) { throw "Inno Setup 6 yok. Kurun (winget install JRSoftware.InnoSetup) ya da -SkipInstaller verin." }
}

# Önceki paketten kalan dosya yenisine karışmasın.
if (Test-Path $app) { Remove-Item -Recurse -Force $app }
New-Item -ItemType Directory -Force $app | Out-Null

if (-not $SkipShell) { & (Join-Path $PSScriptRoot 'build-shell.ps1') -Platform $Platform -Out $app -Version $Version }

# Directory.Build.targets motorları ve lisanslarını pakete artifacts/engine'den kopyalar.
& (Join-Path $PSScriptRoot 'fetch-engine.ps1') -Platform $Platform

# .NET, Windows App SDK ve arşiv motorları pakete dahil: hedef bilgisayarda hiçbir şey kurulu olmasa da çalışır.
dotnet publish (Join-Path $root 'src/AfuZip.App') -c Release "-p:Platform=$Platform" -r $rid --self-contained true "-p:Version=$Version" -o $app
if ($LASTEXITCODE) { throw "Uygulama yayımlanamadı" }

$required = @(
  'AfuZip.exe', '7z.dll', '7z-zs.dll', '7-Zip-License.txt', '7-Zip-ZS-License.txt', '7-Zip-ZS-codecs.txt'
  'Assets/AfuZip.ico', 'Assets/Arsiv.ico', 'Assets/Fonts/BricolageGrotesque.ttf', 'Assets/Fonts/BricolageGrotesque-OFL.txt'
)
if (-not $SkipShell) { $required += 'AfuZip.ShellExtension.dll' }
$missing = $required | Where-Object { -not (Test-Path (Join-Path $app $_)) }
if ($missing) { throw "Pakette eksik: $($missing -join ', ')" }

$packages = @(Join-Path $artifacts "AfuZip-v$Version-$rid.zip")
# Compress-Archive değil: Windows PowerShell 5.1'deki, zip içindeki yolları standarda aykırı olarak '\' ile yazar.
[AppContext]::SetSwitch('Switch.System.IO.Compression.ZipFile.UseBackslash', $false)
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
Remove-Item $packages[0] -ErrorAction SilentlyContinue
[IO.Compression.ZipFile]::CreateFromDirectory($app, $packages[0], [IO.Compression.CompressionLevel]::Optimal, $true)

if (-not $SkipInstaller) {
  & $iscc /Q "/DAppVersion=$Version" "/DArch=$arch" "/DSourceDir=$app" (Join-Path $root 'installer/AfuZip.iss')
  if ($LASTEXITCODE) { throw "Kurulum programı derlenemedi" }
  $packages += Join-Path $artifacts "AfuZip-v$Version-setup-$arch.exe"
}

Write-Host "`nAFU Zip $Version ($Platform)"
Get-Item $packages | ForEach-Object { Write-Host ("  {0}  {1:N1} MB" -f $_.FullName, ($_.Length / 1MB)) }
