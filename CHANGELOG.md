# Değişiklik günlüğü

Sürümler [Releases](https://github.com/MihrimatriX/afu-zip/releases) sayfasında. Biçim [Keep a Changelog](https://keepachangelog.com/tr-TR/1.1.0/).

## [0.7.1] - 2026-12-06

### Eklendi
- 7-Zip motoru (7z.dll, 7-Zip 26.06) kurulum programına ve taşınabilir zip'e dahil; kullanıcının 7-Zip kurmasına gerek yok.
  `tools/fetch-engine.ps1` resmî paketi SHA-256 ile doğrulayıp açar; lisans metni `7-Zip-License.txt` olarak gelir.
- CI, kurulum programını sessizce kurup kaldırarak dosyaları ve Explorer kaydını denetler.
- Tanıtım sitesine gerçek ekran görüntüleri; kullanım kılavuzu `docs/KULLANIM.md`.

### Değişti
- Testler ve duman testleri, imajdaki 7-Zip yerine dağıtılan 7z.dll ile çalışır.
- Site `gh-pages` dalı yerine GitHub Pages iş akışıyla (`deploy-pages`) yayınlanır.
- `global.json` daha yeni .NET SDK ana sürümleriyle de derlemeye izin verir.
- Motor arama sırası: kurulu 7-Zip ZS (Zstandard için), sonra paketteki 7z.dll, sonra kurulu 7-Zip.

### Düzeltildi
- Seviye 0, 7z ve zip'te dosyaları gerçekten sıkıştırmadan saklar.
- Derleme çıktısı (`publish/`) depodan çıkarıldı.

## [0.7.0] - 2026-11-01

### Eklendi
- Kurulum programı (Inno Setup): yönetici izni istemez, Başlat menüsü, Explorer menüsü ve "Birlikte aç" kaydı, Program Ekle/Kaldır.
- C++ Explorer eklentisi: seçime göre değişen sağ tık menüsü; Windows 11 yeni menüsü için sparse paket (imzalı sürümle gelecek).

## [0.6.0] - 2026-11-01

### Kaldırıldı
- Önizleme: AFU Zip yalnızca arşiv programı.

## [0.5.1] - 2026-11-01

### Değişti
- Daha sade arayüz: simge komutlar, durum çubuğu yerine kısa bildirimler, sağ tık menüsü.

## [0.5.0] - 2026-11-01

### Değişti
- Yeni arayüz: kompakt düzen, ayarlar sekmesi, Windows teması (Mica, vurgu rengi).

### Düzeltildi
- Dar listede sütunlar gizlenir; gizli sütunda satır uzaması giderildi.

## [0.4.2] - 2026-11-01

### Düzeltildi
- Sekme içeriği pencereyi doldurur; solid blokta dosya başına sıkıştırılmış boyut gösterilmez.

## [0.4.1] - 2026-10-31

### Eklendi
- Hata günlüğü (`%LOCALAPPDATA%\AfuZip\logs`).
- Liste öğeleri ekran okuyucuya adıyla görünür.

### Düzeltildi
- Arşiv sekmesinin açılmaması; açılamayan sekme listede kalmaz.

## [0.4.0] - 2026-10-31

### Eklendi
- Windows entegrasyonu (Faz 4): sağ tık komutları, "Birlikte aç", Explorer'a sürükleme, dışarıda düzenleme, bildirimler, görev çubuğu.
- Sürüm yükseltilince otomatik paketleme ve yayın; tanıtım sitesi.

## 0.3.0

İlk yayın: okuma, çıkarma, oluşturma ve düzenleme (Faz 0, 1, 3).

[0.7.1]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.7.1
[0.7.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.7.0
[0.6.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.6.0
[0.5.1]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.5.1
[0.5.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.5.0
[0.4.2]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.4.2
[0.4.1]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.4.1
[0.4.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.4.0
