# Ana pencere denetimi: başlık çubuğu her yerinden sürüklüyor mu, kenarlardan boyutlanıyor mu, son yerini ve boyunu
# hatırlıyor mu. Derlenmiş uygulamayı açar, Windows'un gördüğü alanları okur ve gerçek fareyle dener.
#
#   ./tools/window-check.ps1 -App artifacts/package/win-x64/AfuZip/AfuZip.exe
#   ./tools/window-check.ps1 -App ... -NoMouse     (bilgisayar kullanılırken: fareye dokunmaz, yalnızca alanları okur)
#
# Açık AFU Zip varken çalışmaz. Kullanıcı ayarlarını geri yükler.
param(
  [Parameter(Mandatory)][string]$App,
  [switch]$NoMouse,
  [string]$Shots
)
$ErrorActionPreference = 'Stop'
$App = (Resolve-Path $App).Path
if (Get-Process AfuZip -ErrorAction SilentlyContinue) { throw 'AFU Zip açık; önce kapatın.' }

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
public static class Win {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct Pt { public int X, Y; }
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
  [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Pt p);
  [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint f);
  [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr res);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint f);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  public static void PerMonitor() { SetThreadDpiAwarenessContext(new IntPtr(-4)); }
  public static IntPtr Find(int pid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p != pid || !IsWindowVisible(h)) return true;
      var c = new StringBuilder(100); GetClassName(h, c, 100);
      if (c.ToString() != "WinUIDesktopWin32WindowClass") return true;
      found = h; return false;
    }, IntPtr.Zero);
    return found;
  }
  public static Rect Bounds(IntPtr h) { Rect r; GetWindowRect(h, out r); return r; }
  // Noktanın Windows için anlamı (1 içerik, 2 başlık, 10-17 kenar). Başka pencere örtüyorsa öne alıp yeniden bakar.
  public static int Hit(IntPtr window, int x, int y) {
    Pt p; p.X = x; p.Y = y; IntPtr res;
    for (int i = 0; i < 20; i++) {
      IntPtr at = WindowFromPoint(p);
      if (GetAncestor(at, 2) == window) {
        SendMessageTimeout(at, 0x84, IntPtr.Zero, (IntPtr)((y << 16) | (x & 0xFFFF)), 2, 2000, out res);
        return (int)res.ToInt64();
      }
      SetWindowPos(window, new IntPtr(-2), 0, 0, 0, 0, 0x13); SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x13);
      Thread.Sleep(150);
    }
    throw new InvalidOperationException("Başka bir pencere AFU Zip'in üstünde; ölçülemedi.");
  }
  static void To(int x, int y) {
    int l = GetSystemMetrics(76), t = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
    mouse_event(0xC001, (int)(((x - l) * 65536L + w / 2) / w), (int)(((y - t) * 65536L + h / 2) / h), 0, UIntPtr.Zero);
  }
  public static void Drag(int x, int y, int dx, int dy) {
    Pt old; GetCursorPos(out old);
    To(x, y); Thread.Sleep(80);
    mouse_event(2, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(80);
    for (int i = 1; i <= 12; i++) { To(x + dx * i / 12, y + dy * i / 12); Thread.Sleep(20); }
    Thread.Sleep(80); mouse_event(4, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(80); To(old.X, old.Y);
  }
  public static void DoubleClick(int x, int y) {
    Pt old; GetCursorPos(out old);
    To(x, y); Thread.Sleep(80);
    for (int i = 0; i < 2; i++) { mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(60); }
    Thread.Sleep(80); To(old.X, old.Y);
  }
}
'@
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
[Win]::PerMonitor()

$script:failed = 0
function Test-That([string]$What, [bool]$Ok, [string]$Detail = '') {
  if (-not $Ok) { $script:failed++ }
  Write-Host ("{0}  {1}{2}" -f $(if ($Ok) { 'tamam' } else { 'HATA ' }), $What, $(if ($Ok -or -not $Detail) { '' } else { "  → $Detail" }))
}

function Start-App([string[]]$Arguments) {
  $start = @{ FilePath = $App; PassThru = $true }
  if ($Arguments) { $start.ArgumentList = $Arguments }
  $script:process = Start-Process @start
  for ($i = 0; $i -lt 150 -and ($script:window = [Win]::Find($process.Id)) -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 200 }
  if ($window -eq [IntPtr]::Zero) { throw 'Pencere 30 saniyede açılmadı' }
  Start-Sleep -Milliseconds 2500 # ilk düzen ve arşivin yüklenmesi
  [void][Win]::SetWindowPos($window, [IntPtr](-1), 0, 0, 0, 0, 0x13) # öne, odağı almadan: başka pencere ölçümü örtmesin
  Start-Sleep -Milliseconds 300
}

function Stop-App {
  [void][Win]::PostMessage($window, 0x10, [IntPtr]::Zero, [IntPtr]::Zero)
  if (-not $process.WaitForExit(15000)) { $process.Kill(); throw 'Uygulama 15 saniyede kapanmadı' }
}

# Düğmeye fareyi oynatmadan basar.
function Invoke-Button([string]$Property, [string]$Value) {
  $condition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::$Property), $Value
  $button = [System.Windows.Automation.AutomationElement]::FromHandle($window).FindFirst('Descendants', $condition)
  if (-not $button) { throw "Düğme bulunamadı: $Value" }
  $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Start-Sleep -Milliseconds 900
}

function Get-Bounds { $r = [Win]::Bounds($window); "$($r.L),$($r.T) $($r.R - $r.L)x$($r.B - $r.T)" }
# Pencerenin sol üst köşesinden DIP uzaklığı; eksi x sağdan sayılır.
function Get-Hit([double]$X, [double]$Y) {
  $r = [Win]::Bounds($window); $scale = [Win]::GetDpiForWindow($window) / 96
  [Win]::Hit($window, $(if ($X -ge 0) { $r.L } else { $r.R }) + [int]($X * $scale), $r.T + [int]($Y * $scale))
}
# UI Automation öğesinin tam merkezinde hit-test yapar (düğme boyu veya sekme genişliği değişse de doğru noktaya bakar).
function Get-ElementHit([string]$Property, [string]$Value) {
  $condition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::$Property), $Value
  $el = [System.Windows.Automation.AutomationElement]::FromHandle($window).FindFirst('Descendants', $condition)
  if (-not $el) { throw "Öğe bulunamadı: $Value" }
  $b = $el.Current.BoundingRectangle
  [Win]::Hit($window, [int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2))
}
function Test-Caption([string]$What, [double[]]$Xs, [double[]]$Ys) {
  $bad = foreach ($y in $Ys) { foreach ($x in $Xs) { $hit = Get-Hit $x $y; if ($hit -ne 2) { "($x,$y)=$hit" } } }
  Test-That "$What pencereyi sürükler" (-not $bad) ($bad -join ' ')
}
function Save-Shot([string]$Name) {
  if (-not $Shots) { return }
  Add-Type -AssemblyName System.Drawing
  New-Item -ItemType Directory -Force $Shots | Out-Null
  $r = [Win]::Bounds($window)
  $image = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
  $graphics = [System.Drawing.Graphics]::FromImage($image)
  $graphics.CopyFromScreen($r.L, $r.T, 0, 0, $image.Size)
  $image.Save((Join-Path $Shots "$Name.png")); $graphics.Dispose(); $image.Dispose()
}

$settings = Join-Path $env:LOCALAPPDATA 'AfuZip\settings.json'
$recent = Join-Path $env:LOCALAPPDATA 'AfuZip\recent.json'
$saved = @{}
foreach ($file in $settings, $recent) { $saved[$file] = if (Test-Path $file) { [IO.File]::ReadAllBytes($file) } }
$work = Join-Path ([IO.Path]::GetTempPath()) "afuzip-pencere-$PID"

try {
  if (Test-Path $settings) { Remove-Item $settings }

  # --- Başlangıç ekranı: sekme yok
  Start-App
  $r = [Win]::Bounds($window); $width = $r.R - $r.L; $height = $r.B - $r.T
  $scale = [Win]::GetDpiForWindow($window) / 96
  $middle = ($width / $scale) / 2
  Write-Host "Pencere: $(Get-Bounds), ölçek %$([int]($scale * 100))"
  Save-Shot 'pencere-baslangic'
  Test-Caption 'Sekme yokken başlık çubuğu' (24, 70, 200, $middle, -260) (6, 14, 22, 32)
  $settingsHit = Get-ElementHit NameProperty 'Ayarlar'
  Test-That 'Ayarlar düğmesi tıklanır' ($settingsHit -eq 1) "$settingsHit"
  $edges = @{ sol = @(10, ($r.L + 3), ($r.T + $height / 2)); 'sağ' = @(11, ($r.R - 4), ($r.T + $height / 2))
              alt = @(15, ($r.L + $width / 2), ($r.B - 4)); 'üst' = @(12, ($r.L + $width / 2), ($r.T + 1)); 'köşe' = @(17, ($r.R - 4), ($r.B - 4)) }
  foreach ($edge in $edges.GetEnumerator()) {
    $hit = [Win]::Hit($window, [int]$edge.Value[1], [int]$edge.Value[2])
    Test-That "Kenardan boyutlanır: $($edge.Key)" ($hit -eq $edge.Value[0]) "$hit"
  }

  # Açıkken sekme gelir ve gider: alanlar yenilenir
  Invoke-Button NameProperty 'Ayarlar'
  Test-That 'Yeni açılan sekme tıklanır' ((Get-Hit 100 24) -eq 1) "$(Get-Hit 100 24)"
  Test-Caption 'Sekme açılınca boş alan' (24, 400, -260) (6, 19, 32)
  Invoke-Button AutomationIdProperty 'CloseButton'
  Test-Caption 'Sekme kapanınca başlık çubuğu' (24, 100, 200, -260) (6, 19, 32)

  if ($NoMouse) {
    [void][Win]::SetWindowPos($window, [IntPtr]::Zero, $r.L + 40, $r.T + 30, $width - 160, $height - 90, 0x14)
  } else {
    [Win]::Drag($r.L + $width / 2, $r.T + [int](19 * $scale), 40, 30); Start-Sleep -Milliseconds 400
    Test-That 'Fareyle sürüklenir' ((Get-Bounds) -eq "$($r.L + 40),$($r.T + 30) ${width}x$height") "$(Get-Bounds)"
    $r = [Win]::Bounds($window)
    [Win]::Drag($r.R - 4, $r.B - 4, -160, -90); Start-Sleep -Milliseconds 400
    Test-That 'Fareyle köşeden boyutlanır' ((Get-Bounds) -eq "$($r.L),$($r.T) $($width - 160)x$($height - 90)") "$(Get-Bounds)"
    $r = [Win]::Bounds($window)
    [Win]::DoubleClick($r.L + 300, $r.T + [int](19 * $scale)); Start-Sleep -Milliseconds 900
    Test-That 'Çift tıklayınca büyür' ([Win]::IsZoomed($window))
    $z = [Win]::Bounds($window)
    [Win]::DoubleClick($z.L + 400, $z.T + [int](24 * $scale)); Start-Sleep -Milliseconds 900
    Test-That 'Çift tıklayınca eski boyuna döner' (-not [Win]::IsZoomed($window))
  }
  [void][Win]::SetWindowPos($window, [IntPtr]::Zero, 0, 0, 100, 100, 0x16); Start-Sleep -Milliseconds 300
  $r = [Win]::Bounds($window)
  Test-That 'Kullanılamayacak kadar küçülmez' ((($r.R - $r.L) / $scale) -ge 500 -and (($r.B - $r.T) / $scale) -ge 340) "$(Get-Bounds)"
  Save-Shot 'pencere-en-kucuk'
  [void][Win]::SetWindowPos($window, [IntPtr]::Zero, 0, 0, $width - 160, $height - 90, 0x16); Start-Sleep -Milliseconds 300
  $before = Get-Bounds
  Stop-App

  # --- Arşivle açılış: sekmeler tıklanır, çevresi sürükler; yer ve boy hatırlanır
  New-Item -ItemType Directory -Force "$work\deneme" | Out-Null
  Set-Content "$work\deneme\not.txt" 'AFU Zip'
  Compress-Archive -Path "$work\deneme" -DestinationPath "$work\deneme.zip"
  Start-App "`"$work\deneme.zip`""
  Test-That 'Son yerinde ve boyunda açılır' ((Get-Bounds) -eq $before) "$(Get-Bounds), beklenen $before"
  Save-Shot 'pencere-arsiv'
  # "+" ile ayarlar düğmesinin arası; küçük ekranda pencere dar açılır, noktalar ona göre
  $r = [Win]::Bounds($window); $middle = (($r.R - $r.L) / $scale) / 2
  Test-Caption 'Sekme varken boş alan' (24, 280, $middle, -260) (6, 14, 22, 32)
  Test-That 'Sekme tıklanır' ((Get-Hit 100 24) -eq 1) "$(Get-Hit 100 24)"
  $addHit = Get-ElementHit AutomationIdProperty 'AddButton'
  Test-That '"+" düğmesi tıklanır' ($addHit -eq 1) "$addHit"
  [void][Win]::ShowWindow($window, 3); Start-Sleep -Milliseconds 700
  Test-Caption 'Büyütülmüşken boş alan' (30, 280, 400, -260) (12, 22, 34)
  Stop-App

  # --- Büyütülmüş kapatıldı
  Start-App
  Test-That 'Büyütülmüş kapatılınca büyütülmüş açılır' ([Win]::IsZoomed($window)) "$(Get-Bounds)"
  [void][Win]::ShowWindow($window, 9); Start-Sleep -Milliseconds 700
  Test-That 'Küçültünce önceki boyuna döner' ((Get-Bounds) -eq $before) "$(Get-Bounds), beklenen $before"
  Stop-App

  # --- Kayıtlı yer artık ekranda değil
  $json = Get-Content $settings -Raw -Encoding UTF8 | ConvertFrom-Json
  $json.Window.X = 30000; $json.Window.Y = -9000
  [IO.File]::WriteAllText($settings, ($json | ConvertTo-Json -Depth 5))
  Start-App
  Test-Caption 'Ekran dışında kapatılmışsa görünür açılır;' (24, 400) (14, 30)
  Stop-App
}
finally {
  if ($process -and -not $process.HasExited) { $process.Kill() }
  foreach ($file in $settings, $recent) {
    if ($saved[$file]) { [IO.File]::WriteAllBytes($file, $saved[$file]) } elseif (Test-Path $file) { Remove-Item $file }
  }
  if (Test-Path $work) { Remove-Item -Recurse -Force $work }
}
if ($failed) { throw "Pencere denetimi: $failed hata" }
Write-Host 'Pencere denetimi geçti'
