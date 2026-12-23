<p align="center">
  <img src="docs/assets/logo.svg" width="96" height="96" alt="AFU Zip logosu">
</p>

<h1 align="center">AFU Zip</h1>

<p align="center">
  <b>Aç, çıkar, sıkıştır.</b> Windows için sade ve güçlü arşiv programı; gereken her şey içinde.<br>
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
<p align="center">
  <img src="docs/assets/screens/olustur.png" width="494" alt="Arşiv oluştur: dosyalar, ad, konum ve tahmini boyutuyla sıkıştırma seçimi">
  <img src="docs/assets/screens/ilerleme.png" width="262" alt="İlerleme penceresi: o anki dosya, dosya sayısı, hız ve kalan süre">
</p>

> **Geliştirme sürümü (v0.7).** [Releases](https://github.com/MihrimatriX/afu-zip/releases) sayfasında kurulum programı
> (`AfuZip-…-setup-x64.exe`, yönetici izni istemez) ve taşınabilir zip var. Arşiv motorları pakete dahildir; ayrıca bir şey
> kurmanız gerekmez. Hata bulursanız [issue açın](https://github.com/MihrimatriX/afu-zip/issues/new/choose).

- **Her biçimi açar:** 7z, ZIP, RAR, TAR ve sıkıştırılmış türleri, ISO, CAB, WIM ve 7-Zip'in tanıdığı ~50 biçim; iç içe arşivler aynı sekmede.
- **Tek tıkla çıkarır:** arşivin yanına, dağınıksa kendi klasörüne; bitince "Klasörü aç".
- **Yöntem bilmeden sıkıştırır:** Hızlı, Dengeli, Maksimum, Arşivlik, Paylaşım, Geliştirici; her birinin yanında tahmini boyutu ve süresi yazar. AES-256, parçalara bölme.
- **Bütün yöntemler, bütün çekirdekler:** LZMA2, Fast LZMA2, Zstandard, Brotli, LZ4, PPMd, BZip2 ve ötesi. Sözlük, iş
  parçacığı ve bellek bilgisayarınıza göre ayarlanır, isterseniz elle seçilir ([ölçümler](docs/OLCUMLER.md)).
- **Kendi kendine yeter:** iki arşiv motoru da (7-Zip ve 7-Zip ZS) uygulamanın içindedir.
- **Arşivi yerinde düzenler:** ekle, sil, yeniden adlandır; yarıda kalan işlem eski arşivi bozmaz.
- **Windows Gezgini gibi:** klasör ağacı, adres çubuğu, geri ve ileri, sütunlar, Windows'un simgeleri ve vurgu rengi. Süren iş hangi
  dosyada olduğunu gösterir.
- **Windows ile bütünleşir:** Explorer sağ tık menüsü (buraya çıkar, klasöre çıkar, 7z, 7z (maksimum) ya da zip olarak sıkıştır), "Birlikte aç",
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

# Arşiv motorları: resmî paketlerden, SHA-256 doğrulamasıyla (artifacts/engine/x64)
./tools/fetch-engine.ps1 -Platform x64

dotnet test --project tests/AfuZip.Tests     # testler
dotnet run --project src/AfuZip.App          # arayüz
dotnet run --project src/AfuZip.Cli -- formats
```

Derleme iki motoru da çıktıya kopyalar (`Directory.Build.targets`); motorlar indirilmemişse uyarır, yayımlama ise durur.

| DLL | Görevi |
| --- | --- |
| `7z.dll` ([7-Zip](https://www.7-zip.org/)) | Arşivleri açar ve LZMA2, Deflate, BZip2, PPMd gibi standart yöntemlerle yazar. Güvenlik düzeltmeleri önce buraya gelir. |
| `7z-zs.dll` ([7-Zip ZS](https://github.com/mcmilk/7-Zip-zstd)) | Yalnızca resmî motorun yapamadığı: Fast LZMA2, Zstandard, Brotli, LZ4, LZ5 ve Lizard ile yazma, bu yöntemlerle yapılmış arşivleri açma |

Başka bir DLL denemek için `AFUZIP_7Z_DLL` ve `AFUZIP_7Z_ZS_DLL` ortam değişkenleri kullanılır.

### Paketler

| Ne zaman | İş akışı | Sonuç |
| --- | --- | --- |
| Herhangi bir dala kod gönderilince | [`package`](https://github.com/MihrimatriX/afu-zip/actions/workflows/package.yml) | Testler geçerse x64 ve ARM64 için kurulum programı ve taşınabilir zip; çalışmanın sayfasında "Artifacts" altında, 30 gün (indirmek için GitHub girişi gerekir). Sürüm: `0.8.0-dev.42` |
| `Directory.Build.props` içindeki `<Version>` yükseltilip main'e gönderilince | [`release`](https://github.com/MihrimatriX/afu-zip/actions/workflows/release.yml) | Aynı paketler [Releases](https://github.com/MihrimatriX/afu-zip/releases) sayfasında yayınlanır |

İkisi de aynı betiği kullanır; paketi kendi bilgisayarınızda da yapabilirsiniz (CMake, MSVC ve Inno Setup 6 gerekir):

```powershell
./tools/package.ps1                             # artifacts/ içine: kurulum programı ve taşınabilir zip
./tools/package.ps1 -SkipShell -SkipInstaller   # yalnızca .NET SDK ile, Explorer eklentisiz zip
```

Değişiklikler: [CHANGELOG.md](CHANGELOG.md).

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
| `tools/` | Paketleme, motor indirme, eklenti derleme ve imzalama, simge çizimi, ekran görüntüsü betikleri; Windows 11 menüsü için sparse paket bildirimi |
| `docs/` | Tanıtım sitesi (GitHub Pages), kullanım kılavuzu, ölçümler ve kimlik kuralları ([KIMLIK.md](docs/KIMLIK.md)) |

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
| 5 | Sıkıştırma gücü: bütün yöntemler pakette, donanıma göre ayar, büyük sözlük, "Arşivlik" kipi, paralel açma ✅; dosya türüne göre yöntem (metne PPMd, WAV'a Delta) | sürüyor |
| 6 | İmzalı sürüm (Windows 11 yeni menüsü, SmartScreen uyarısız kurulum), sertleştirme ve 1.0 | imza başvurusu ([SIGNING.md](SIGNING.md)) |

## Lisans

AFU Zip [MIT lisansı](LICENSE) ile dağıtılır. Paketlerdeki `7z.dll` ve `7z-zs.dll`, 7-Zip ile 7-Zip ZS'nin
değiştirilmemiş ikilileridir (GNU LGPL 2.1 + unRAR kısıtı); lisans metinleri yanlarında gelir. RAR yalnızca okunur, çünkü unRAR lisansı kodun RAR
sıkıştırıcısı yapmak için kullanılmasını yasaklar. Diğer bileşenler: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
