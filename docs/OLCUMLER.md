# Sıkıştırma ölçümleri

Presetlerin yöntem ve seviyeleri buradaki ölçümlerle seçildi; oluşturma penceresindeki süre tahminleri de bu hızlara
dayanır.

**Bilgisayar:** Ryzen 9 5900X (12 çekirdek, 24 iş parçacığı), 64 GB bellek, NVMe SSD, Windows 11.
**Motorlar:** 7-Zip 26.06 (`7z.dll`) ve 7-Zip ZS 26.05-v1.5.7-R1 (`7z-zs.dll`), ikisi de AFU Zip'in içinden.
**Tarih:** Aralık 2026. Her satır tek çalıştırmadır; süreler çalıştırmadan çalıştırmaya biraz değişir. Oran,
arşivin kaynağa göre boyutudur: küçük olan iyidir. Başka bir programla karşılaştırma yapılmadı.

## Presetler: 504 MB program dosyası

Uygulamanın x64 ve ARM64 derlemeleri birlikte: birbirine benzeyen büyük dosyalar, büyük sözlüğün işe yaradığı durum.

| Preset | Ayar | Arşiv | Oran | Süre | En çok bellek |
| --- | --- | --- | --- | --- | --- |
| Hızlı | 7z · Zstandard 3 | 170 MB | %33,7 | 1,3 sn | 0,3 GB |
| Dengeli | 7z · Fast LZMA2 7 | 122 MB | %24,3 | 12 sn | 0,5 GB |
| Maksimum | 7z · Fast LZMA2 9, 1 GB'a kadar sözlük | 98 MB | %19,5 | 24 sn | 3,6 GB |
| Arşivlik | 7z · LZMA2 9, 2 GB'a kadar sözlük | 97 MB | %19,3 | 161 sn | 5,2 GB |
| Paylaşım | zip · Deflate 6 | 182 MB | %36,1 | 4,4 sn | |
| *Önceki Maksimum* | 7z · LZMA2 9, 256 MB sözlük | 118 MB | %23,5 | 76 sn | 5,6 GB |

Sözlük veriden büyük ayrılmaz; bu kümede Maksimum ve Arşivlik 512 MB kullandı. Geliştirici presetinin yöntemi
(Zstandard 19) aynı dosyalarda, 7z içinde ölçüldü: 141 MB, %28,0, 24 sn.

## Yöntemler: 243 MB program dosyası (x64 derlemesi)

| Yöntem | Oran | Süre |
| --- | --- | --- |
| LZ4 1 | %51,3 | 0,5 sn |
| Zstandard 3 | %34,7 | 0,7 sn |
| Zstandard 9 | %31,7 | 2,4 sn |
| Zstandard 19 | %28,1 | 21,8 sn |
| Brotli 9 | %30,0 | 16,9 sn |
| Brotli 11 | %27,0 | 65,1 sn |
| PPMd 9 | %31,5 | 41,8 sn |
| LZMA2 1 | %30,4 | 1,5 sn |
| LZMA2 5 | %26,1 | 9,3 sn |
| LZMA2 9 | %25,0 | 49,9 sn |
| LZMA2 9, kelime 273 | %24,9 | 57,8 sn |
| Fast LZMA2 5 | %26,6 | 4,3 sn |
| Fast LZMA2 7 | %25,8 | 5,9 sn |
| Fast LZMA2 9, 256 MB sözlük, kelime 273 | %25,1 | 11,3 sn |
| zip · Deflate 6 | %37,9 | 2,6 sn |
| zip · Deflate 9 | %37,4 | 18,9 sn |

## Yöntemler: Silesia kümesi (202 MB; metin, veritabanı, program, görüntü)

| Yöntem | Oran | Süre |
| --- | --- | --- |
| Zstandard 3 | %31,2 | 0,3 sn |
| Fast LZMA2 7 | %23,2 | 5,4 sn |
| Fast LZMA2 9, 256 MB sözlük, kelime 273 | %23,0 | 8,2 sn |
| LZMA2 5 (blok ayarından önce) | %23,4 | 29,9 sn |
| LZMA2 9 | %23,0 | 66,0 sn |
| LZMA2 9, kelime 273 | %22,8 | 75,5 sn |
| PPMd 9 | %22,7 | 42,5 sn |

## Bundan çıkan kararlar

- **Dengeli ve Maksimum: Fast LZMA2.** Bütün çekirdekler tek sözlüğü paylaşır; LZMA2 ise her iş parçacığı çiftine ayrı
  sözlük ister ve 9. seviyede bu bilgisayarın çoğunu boş bırakır (ortalama 1,7 çekirdek). Ürettiği akış standart
  LZMA2'dir; arşivleri resmî 7-Zip de açar.
- **Hızlı: Zstandard 3.** LZMA2'nin en hızlı seviyesinden daha hızlı. Bedeli: 7z içindeki Zstandard'ı resmî 7-Zip açamaz.
- **Arşivlik: LZMA2.** Fast LZMA2'nin 1 GB sınırını aşan sözlük ve biraz daha küçük arşiv, birkaç kat uzun süre.
- **LZMA2 5'te blok boyutu.** Varsayılan blok sözlüğün dört katıdır ve 243 MB'lık iş az sayıda çekirdekte kalıyordu.
  Bloğu sözlük boyuna indirmek süreyi 24–27 sn'den 9,3 sn'ye düşürdü, arşivi %1,2 büyüttü. tar.xz 6'da aynı düzeltme
  56,8 sn'yi 14,3 sn'ye indirdi (%23,4 → %23,7).
- **zip + Zstandard'da bellek.** Motor her dosyaya bütün iş parçacıklarını verdiğinden 3. seviye 22 GB bellek
  kullanıyordu. İş parçacıkları dosyalara bölününce 2 GB'a indi; 9. seviyede 32,8 GB'tan 5,3 GB'a.

## Açma

Zip dosya dosya, 7z blok blok paralel açılır (yalnızca SSD'de; tek bloklu solid arşiv sırayla).

| Arşiv (504 MB) | Test, önce | Test, şimdi |
| --- | --- | --- |
| zip · Deflate | 2,2 sn | 0,3 sn |
| zip · PPMd | 33,3 sn | 4,7 sn |

gzip tek iş parçacıklıdır, bzip2 9 ise yavaştır (505 MB, 37,5 sn); hız gerekiyorsa tar.zst seçin.
