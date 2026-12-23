# Değişiklik günlüğü

Sürümler [Releases](https://github.com/MihrimatriX/afu-zip/releases) sayfasında. Biçim [Keep a Changelog](https://keepachangelog.com/tr-TR/1.1.0/).

## [Yayınlanmadı]

### Düzeltildi
- Bir dosya okunamadığında yalnızca "7-Zip arşivi yazamadı (0x80004005)" deniyordu. Artık hangi dosyanın neden
  okunamadığı yazar; örneğin dosyanın bir bölümünü başka bir programın kilitlediği. Oluşturma, düzenleme, test ve
  çıkarmada, iki motorda da.
- Bozuk bir 7z düzenlenirken bozuk dosyanın adı ve arşivin değiştirilmediği söylenir (önce `0x20000002` gibi bir kod).
- Bellek yetmeyince ve Windows hatalarında kodun yanında açıklaması da görünür.

## [0.8.1] - 2026-12-23

### Düzeltildi
- Pencere başlık çubuğundan sürüklenemiyor, çift tıklayınca büyümüyordu. Artık sekmeler ve düğmeler dışında başlık
  çubuğunun her yeri pencereyi sürükler.
- Pencere her açılışta aynı boyda geliyordu; artık son kapatıldığı yerde ve boyda, büyütülmüşse büyütülmüş açılır.
- Pencere kullanılamayacak kadar küçültülebiliyordu.

### Eklendi
- `tools/window-check.ps1`: pencereyi gerçek fareyle sürükleyip boyutlandırarak dener; `package` iş akışı her pakette
  çalıştırır.

## [0.8.0] - 2026-12-23

### Eklendi
- İkinci arşiv motoru da pakette: 7-Zip ZS 26.05 (`7z-zs.dll`). Zstandard, Fast LZMA2, Brotli, LZ4, LZ5, Lizard ve tar.zst
  için artık hiçbir şey kurmak gerekmez.
- "Arşivlik" seçeneği: LZMA2 9, 2 GB'a kadar sözlük.
- Oluşturma penceresinde ve komut satırında bütün yöntemler, sözlük, kelime boyu ve bellek sınırı (`--method`,
  `--dictionary`, `--word`, `--solid`, `--memory`); işin kullanacağı iş parçacığı, sözlük ve bellek önceden gösterilir.
- Sağ tık menüsünde "7z olarak sıkıştır (maksimum)".
- SSD'de zip ve çok bloklu 7z paralel açılır ve test edilir.
- Presetlerin dayandığı ölçümler: `docs/OLCUMLER.md`.
- Süren iş hangi dosyada olduğunu gösterir: dosyanın simgesi, adı ve klasörü, kaçıncı dosya olduğu, hız ve kalan süre.
  Sıkıştırma, çıkarma, test ve düzenlemede, iki motorda da.
- Arşivin içi Windows Gezgini gibi gezilir: geri, ileri, üst klasör, adres çubuğu, farenin yan düğmeleri, harf yazarak bulma.
  Geri dönünce içinden çıkılan klasör seçili kalır.
- Klasör ağacında kılavuz çizgileri; ağaç her zaman açık klasörü gösterir.
- "Tür" sütunu ve Windows'un dosya simgeleri. Sütunlar aralarındaki çizgiden genişletilir, başlığa sağ tıklayınca seçilir.
- Yeni logo, uygulama ve arşiv dosyası simgeleri. Kurallar: `docs/KIMLIK.md`.
- "Arşiv oluştur"da her sıkıştırma seçeneği tahmini boyutunu ve süresini gösterir.
- Biten işin bildiriminde "Klasörü aç" ya da "Dosyayı göster" düğmesi.
- Her kod gönderiminde otomatik paket (`package` iş akışı): testler geçerse x64 ve ARM64 kurulum programı ve taşınabilir
  zip. x64 kurulum programı yüklenmeden önce kurulup denenir. Yayınlanan sürüm de aynı yoldan geçer; aynı paket
  bilgisayarda `tools/package.ps1` ile yapılır.

### Değişti
- Arayüz sadeleşti ve Windows'un kendi görünümüne geçti: renkler, yazı, simgeler ve ilerleme çubuğu sistemindir.
- Başlangıç ekranı: "Arşiv aç", "Arşiv oluştur" ve son açılanlar. Dosyalar pencerenin her yerine bırakılabilir; **+** düğmesi bu
  ekrana döner.
- Kısa süren işler pencere açmaz; sonucu bir bildirim söyler.
- Çıkarma tek tıkta: düğme seçime göre "Tümünü çıkar", "Seçileni çıkar" ya da "3 öğeyi çıkar" der.
- "Arşiv oluştur" ad, konum ve sıkıştırma sorar; geri kalanı "Gelişmiş ayarlar"dadır. Aynı adda arşiv varsa adın altında uyarır
  ve boş bir ad önerir.
- Bütün iletiler sadeleşti ("312 dosya çıkarıldı."); teknik ayrıntılar "Arşiv bilgisi"ne taşındı.
- Dengeli ve Maksimum, bütün çekirdekleri kullanan Fast LZMA2'ye geçti (arşivleri resmî 7-Zip de açar). Maksimum 1 GB'a
  kadar sözlük kullanır.
- Hızlı artık her bilgisayarda Zstandard 3 kullanır; bu arşivleri resmî 7-Zip açamaz, pencere bunu belirtir.
- İş parçacığı, sözlük ve blok boyutu veriye, çekirdek sayısına ve boş belleğe göre ayarlanır.
- Arşivleri her zaman paketteki resmî 7-Zip açar; 7-Zip ZS yalnızca onun tanımadığı yöntemlerde devreye girer. Motor arama
  sırası: ortam değişkeni, uygulama klasörü, kurulu program.

### Düzeltildi
- İş sürerken %100 yazabiliyordu; artık yalnızca bitince yazar.
- Parola yanlış yazılınca iş başarısız sayılıyordu; artık yeniden sorulur. "Vazgeç" de hata olarak gösterilmez.
- Sağ tıkla parolalı arşiv çıkarılırken parola penceresi açılmayabiliyordu.
- Başarısız ya da iptal edilen çıkarma arkada boş klasör bırakıyordu.
- Türkçe harfli zip parolası anlaşılmaz bir hata veriyordu; pencere artık nedenini yazar ve 7z önerir.
- Uygulama teması Windows'unkinden farklıyken pencereler ve kapatma düğmesi yanlış renkte kalıyordu.
- zip + Zstandard her dosyaya bütün iş parçacıklarını verip onlarca GB bellek kullanabiliyordu.
- LZMA2 5 ve tar.xz birkaç yüz MB'lık işlerde çekirdeklerin çoğunu boş bırakıyordu.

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

[0.8.1]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.8.1
[0.8.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.8.0
[0.7.1]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.7.1
[0.7.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.7.0
[0.6.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.6.0
[0.5.1]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.5.1
[0.5.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.5.0
[0.4.2]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.4.2
[0.4.1]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.4.1
[0.4.0]: https://github.com/MihrimatriX/afu-zip/releases/tag/v0.4.0
