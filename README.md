<p align="center">
  <img src="docs/assets/logo.svg" width="96" height="96" alt="AFU Zip logosu">
</p>

<h1 align="center">AFU Zip</h1>

<p align="center">
  Windows için sade ve güçlü arşiv programı: 7-Zip'in motoru, tek pencere, gereksiz hiçbir şey.<br>
  <a href="https://mihrimatrix.github.io/afu-zip/"><b>Tanıtım sitesi</b></a> ·
  <a href="https://github.com/MihrimatriX/afu-zip/releases/latest">İndir</a> ·
  <a href="docs/KULLANIM.md">Kullanım kılavuzu</a> ·
  <a href="#yol-haritası">Yol haritası</a>
</p>

<p align="center">
  <a href="https://github.com/MihrimatriX/afu-zip/actions/workflows/ci.yml"><img src="https://github.com/MihrimatriX/afu-zip/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <img src="https://img.shields.io/badge/WinUI-3-0078D4" alt="WinUI 3">
  <img src="https://img.shields.io/badge/lisans-MIT-green" alt="MIT">
</p>

<p align="center">
  <img src="docs/assets/screens/arsiv-koyu.png" width="760" alt="Koyu temada AFU Zip: klasör ağacı ve arşiv içeriği">
</p>

> **Geliştirme sürümü (v0.7).** [Releases](https://github.com/MihrimatriX/afu-zip/releases) sayfasında kurulum programı
> (`AfuZip-…-setup-x64.exe`, yönetici izni istemez) ve taşınabilir zip var. 7-Zip motoru pakete dahildir; ayrıca bir şey
> kurmanız gerekmez. Hata bulursanız [issue açın](https://github.com/MihrimatriX/afu-zip/issues/new/choose).

- **Her biçimi açar:** 7z, ZIP, RAR, TAR ve sıkıştırılmış türleri, ISO, CAB, WIM ve 7-Zip'in tanıdığı ~50 biçim; iç içe arşivler aynı sekmede.
- **Amaç seçerek sıkıştırır:** Hızlı, Dengeli, Maksimum, Paylaşım, Geliştirici; boyut ve süre tahminiyle. AES-256, cilt bölme.
- **Arşivi yerinde düzenler:** ekle, sil, yeniden adlandır; yarıda kalan işlem eski arşivi bozmaz.
- **Windows ile bütünleşir:** Explorer sağ tık menüsü (buraya çıkar, klasöre çıkar, 7z/zip olarak sıkıştır), "Birlikte aç",
  Explorer'a sürükleyip bırakma, dışarıda düzenlenen dosyayı arşive geri yazma, görev çubuğunda ilerleme, bildirimler.
- **Güvenli varsayılanlar:** zip slip, zip bomb, ADS ve aygıt adlarına karşı korumalı çıkarma; Mark-of-the-Web korunur.

Menüler, kısayollar, presetler ve komut satırı: [docs/KULLANIM.md](docs/KULLANIM.md).

## Kaynaktan derleme

Gereksinimler: Windows 11 (x64 veya ARM64), .NET 10 SDK; Visual Studio 2026 ("Windows application development" iş yükü)
ya da yalnızca `dotnet` CLI. Explorer eklentisi için (isteğe bağlı) CMake ve MSVC: `tools/build-shell.ps1`. Eklenti
olmadan da çalışır; sağ tık menüsü o zaman sabit başlıklarla gelir.

```powershell
git clone https://github.com/MihrimatriX/afu-zip.git
cd afu-zip

# Arşiv motoru: resmî 7-Zip paketinden SHA-256 doğrulamasıyla 7z.dll
./tools/fetch-engine.ps1 -Platform x64 -Out artifacts/engine
$env:AFUZIP_7Z_DLL = "$PWD\artifacts\engine\7z.dll"

dotnet test --project tests/AfuZip.Tests     # testler
dotnet run --project src/AfuZip.App          # arayüz
dotnet run --project src/AfuZip.Cli -- formats
```

`AFUZIP_7Z_DLL` ayarlı değilse AFU Zip sırayla kurulu [7-Zip ZS](https://github.com/mcmilk/7-Zip-zstd)'ye, uygulama
klasörüne ve kurulu [7-Zip](https://www.7-zip.org/)'ye bakar. Zstandard ile sıkıştırma (Hızlı ve Geliştirici presetleri)
için 7-Zip ZS gerekir; kuruluysa kendiliğinden kullanılır.

Sürüm çıkarmak: `Directory.Build.props` içindeki `<Version>` yükseltilip main'e gönderilince `release` iş akışı kurulum
programını ve zip paketlerini derleyip GitHub'da yayınlar. Değişiklikler: [CHANGELOG.md](CHANGELOG.md).

## Yapı

| Proje | Sorumluluk |
| --- | --- |
| `AfuZip.Core` | Modeller ve arayüzler, format tespiti, güvenli yol, çıkarma oturumu, akıllı çıkarma, klasör ağacı, iç içe arşivler, motor yönlendirme, görev kuyruğu, düzenleme planlayıcısı, presetler ve tahmin |
| `AfuZip.Engine.SevenZip` | 7z.dll'i source-generated COM (`[GeneratedComInterface]`) ile C#'tan sürer: okuma, çıkarma, test, parola, çok ciltli arşivler; oluşturma ve güncelleme |
| `AfuZip.Engine.Managed` | Native bağımlılığı olmayan yedek motor: ZIP, TAR, tar.gz, GZip |
| `AfuZip.Cli` | `afuzip` komutu: formats, sniff, list, x, t, a, d, rn |
| `AfuZip.App` | WinUI 3 (Windows App SDK): sekmeler, arşiv listesi, oluşturma diyaloğu, görev kuyruğu, ayarlar, Explorer entegrasyonu |
| `AfuZip.ShellExtension` | C++ Explorer eklentisi (`IExplorerCommand`): klasik menüde dinamik başlıklar, Windows 11 menüsü için paketli COM sunucusu |
| `AfuZip.Tests` | xUnit v3: çoğu her platformda, 7z.dll testleri yalnızca Windows'ta |
| `installer/` | Inno Setup kurulum programı (kullanıcı başına, `--register` / `--unregister`) |
| `tools/` | Motor indirme, eklenti derleme ve imzalama, ekran görüntüsü betikleri; Windows 11 menüsü için sparse paket bildirimi |
| `docs/` | Tanıtım sitesi (GitHub Pages) ve kullanım kılavuzu |

## Güvenlik varsayılanları

Her motor çıkarmayı `ExtractionSession` üzerinden yapar:

- `..` içeren yollar reddedilir; mutlak yollar, `:` (ADS), `CON`/`NUL` gibi aygıt adları ve sondaki nokta/boşluklar zararsız hale getirilir
- Sembolik linkler oluşturulmaz
- Toplam boyut ve genişleme oranı sınırı (zip bomb); yarım kalan dosya silinir
- İnternetten gelen arşivin Mark-of-the-Web işareti çıkarılan dosyalara, iç içe arşivlere de aktarılır
- Çok ciltli arşivler yalnızca ilk cildin klasöründeki dosyaları cilt olarak açabilir

Güvenlik açığı bildirimi: [SECURITY.md](SECURITY.md).

## Yol haritası

| Faz | İçerik | Durum |
| --- | --- | --- |
| 0 | 7z.dll köprüsü (source-generated COM), yönetilen yedek motor, CLI | ✅ |
| 1 | Okuma: sekmeler, klasör ağacı, arama, iç içe arşivler, görev kuyruğu, parola | ✅ |
| 2 | Önizleme (0.6'da kaldırıldı: AFU Zip yalnızca arşiv programı) | ― |
| 3 | Oluşturma ve düzenleme: presetler, tahmin, AES-256, ciltler, ekle/sil/yeniden adlandır | ✅ |
| 4 | Windows entegrasyonu: sağ tık menüsü, Birlikte aç, dışarı sürükle, dışarıda düzenle, bildirimler, görev çubuğu, kurulum programı | ✅ |
| 5 | Sıkıştırma gücü: dosya türüne göre yöntem (metne PPMd, WAV'a Delta, programlara BCJ2), büyük sözlük, "Arşivlik" kipi | sırada |
| 6 | İmzalı sürüm (Windows 11 yeni menüsü, SmartScreen uyarısız kurulum), sertleştirme ve 1.0 | imza başvurusu ([SIGNING.md](SIGNING.md)) |

## Lisans

AFU Zip [MIT lisansı](LICENSE) ile dağıtılır. Paketlerdeki 7z.dll, 7-Zip'in değiştirilmemiş resmî ikilisidir (GNU LGPL 2.1 +
unRAR kısıtı) ve lisans metni `7-Zip-License.txt` olarak yanında gelir. RAR yalnızca okunur, çünkü unRAR lisansı kodun RAR
sıkıştırıcısı yapmak için kullanılmasını yasaklar. Diğer bileşenler: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
