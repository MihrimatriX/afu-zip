# AFU Zip kullanım kılavuzu

Kurulum ve genel bakış için [README](../README.md) ve [tanıtım sitesi](https://mihrimatrix.github.io/afu-zip/).

## Komut satırı

```powershell
afuzip formats               # motorlar ve 7z.dll'in tanıdığı formatlar
afuzip list ornek.7z         # içerik (tar.xz, .7z.001 otomatik açılır)
afuzip x ornek.rar           # akıllı çıkarma: arşivin yanına
afuzip x ornek.rar -o cikti  # belirli klasöre
afuzip t ornek.zip           # CRC testi, diske yazmaz
afuzip sniff supheli.pdf     # içerik imzasından format tespiti

# Oluşturma ve düzenleme
afuzip a yedek.7z Belgeler                   # Dengeli preset (uzantıdan)
afuzip a yedek.7z Belgeler -m max            # fast, balanced, max, ultra, share, dev
afuzip a yedek.7z Belgeler -mm LZ4 -x 1      # yöntem ve seviye
afuzip a arsiv.7z Belgeler -mm LZMA2 -x 9 -md 1g -mfb 273 -mmem 16g   # sözlük, kelime boyu, bellek sınırı
afuzip a gizli.7z Belgeler -p "Parola" -he   # AES-256 + dosya adlarını şifrele
afuzip a buyuk.7z Videolar -v 4g             # ciltlere böl: buyuk.7z.001, .002…
afuzip a proje.tar.zst src                   # tar + zstd
afuzip a yedek.7z yeni.txt                   # arşiv varsa içine ekler
afuzip d yedek.7z Belgeler/eski              # dosya veya klasör sil
afuzip rn yedek.7z Belgeler/notlar.txt plan.txt
```

Kaynaktan çalıştırırken `afuzip` yerine `dotnet run --project src/AfuZip.Cli --` yazın.

Parola gerekiyorsa CLI gizli girişle sorar; `--password` ile de verilebilir. Yanlışsa tekrar sorulur.

## Oluşturma ve düzenleme

- **Arşiv oluştur** (Ctrl+N, başlangıç ekranındaki "Arşiv oluştur" ya da arşiv olmayan dosyaları pencereye sürükleyin):
  adı ve konumu verip **Sıkıştırma** listesinden birini seçersiniz. Her satırda, eklediğiniz dosyalar için yaklaşık boyut ve
  süre yazar.

  | Sıkıştırma | Biçim | Ne zaman |
  | --- | --- | --- |
  | Hızlı | 7z · Zstandard 3 · solid | Büyük dosyalar, günlük yedek. AFU Zip, NanaZip ve 7-Zip ZS açar; **resmî 7-Zip açamaz** |
  | Dengeli | 7z · Fast LZMA2 7 · solid | Çoğu iş |
  | Maksimum | 7z · Fast LZMA2 9 · 1 GB'a kadar sözlük | Dağıtım, saklama |
  | Arşivlik | 7z · LZMA2 9 · 2 GB'a kadar sözlük | En küçük arşiv; Maksimum'dan birkaç kat yavaş |
  | Paylaşım | zip · Deflate 6 | Karşı tarafın ne kullandığı bilinmiyorsa |
  | Geliştirici | tar.zst · 19 | Linux, CI, paketler |

  Fast LZMA2 standart LZMA2 akışı üretir: Dengeli ve Maksimum arşivlerini 7-Zip de açar. Hepsinin hızı ve oranı:
  [OLCUMLER.md](OLCUMLER.md).

  İçerik zaten sıkıştırılmışsa (video, jpg, zip) ya da seçilen yöntemi başka programlar açamıyorsa pencere bunu yazar.
  Aynı adda bir arşiv varsa adın altında söyler ve boş bir ad önerir.
- **Gelişmiş ayarlar:** biçim (7z, zip, tar, tar.gz/xz/bz2/zst), yöntem, seviye, solid, sözlük, kelime boyu, iş
  parçacığı, bellek sınırı ve parçalara bölme (100 MB, 700 MB, FAT32 için 4 GB, özel). Bunlardan biri değişince
  tahmin "Kendi ayarlarınız" satırında yazar.

  | Biçim | Yöntemler |
  | --- | --- |
  | 7z | Fast LZMA2, LZMA2, Zstandard, LZ4, Brotli, PPMd, LZMA, BZip2, LZ5, Lizard, sıkıştırmasız |
  | zip | Deflate, Zstandard, LZMA, PPMd, BZip2, Deflate64, sıkıştırmasız |

- **Donanıma göre ayar:** "Otomatik" bırakılan değerler bilgisayara göre seçilir. Bütün çekirdekler kullanılır, sözlük
  veriden büyük ayrılmaz, iş boş belleğe sığmıyorsa önce iş parçacığı, sonra sözlük küçülür. Büyük sözlük açarken de
  bellek ister: 1 GB sözlüklü arşivi açacak bilgisayarda yaklaşık 1 GB boş bellek olmalı (pencerede yazar).
- **Şifreleme:** AES-256 (7z ve zip); 7z'de dosya adları da gizlenebilir. Parola hiçbir yere kaydedilmez.
  Zip parolasında yalnızca İngilizce harf, rakam ve işaret olabilir; Türkçe harfli parola için 7z seçin.
- **Arşivi düzenleme** (7z, zip, tar, wim): Ekle (veya listeye sürükle), Sil (Del), Yeniden adlandır (F2).
  Klasör yeniden adlandırılınca içindekiler de taşınır. Değişmeyen girdiler yeniden sıkıştırılmaz.
  Aynı adlı dosya varsa sorulur (değiştir / atla / vazgeç). Şifreli arşivde parola düzenlemeden önce doğrulanır;
  yeni dosyalar aynı parolayla şifrelenir.
- **Güvenli yazma:** arşiv önce aynı klasörde geçici adla yazılır, diske tam yazıldıktan sonra eskisinin yerine konur
  (ReplaceFile: "internetten geldi" işareti ve izinler korunur); iptal veya hata eski arşivi bozmaz. Hatalı (eksik cilt,
  yarım indirme) ve ciltli arşivler düzenlenmez.

## Windows entegrasyonu

**Kurulum programı** (`AfuZip-…-setup-x64.exe`) 7-Zip gibi her şeyi kendisi yapar: yalnızca geçerli kullanıcıya kurar
(yönetici izni istemez), Başlat menüsüne ekler, sağ tık menüsünü ve "Birlikte aç" kaydını açar, Program Ekle/Kaldır'dan
kaldırılınca hepsini temizler. Taşınabilir zip'te aynı kayıt başlangıç ekranındaki "Ekle" düğmesiyle ya da
**Ayarlar → Windows → Sağ tık menüsü** ile yapılır (komut satırından: `AfuZip.exe --register` / `--unregister`).

Sağ tık → **AFU Zip** alt menüsü seçime göre değişir (başlıklar `AfuZip.ShellExtension.dll` eklentisinden gelir):

| Seçim | Komutlar |
| --- | --- |
| Arşiv(ler) | AFU Zip'te aç, Buraya çıkar (akıllı), `"proje\"` klasörüne çıkar, Test et, ve aşağıdakiler |
| Her dosya ve klasör | Arşive ekle…, `"Belgeler.7z"` olarak sıkıştır, `"Belgeler.7z"` olarak sıkıştır (maksimum), `"Belgeler.zip"` olarak sıkıştır |
| "Birlikte aç" ve Ayarlar → Varsayılan uygulamalar | 23 arşiv uzantısı (zip tabanlı belgeler hariç) |

- Sağ tık işleri ana pencereyi açmaz: küçük bir ilerleme penceresi o anda hangi dosyanın işlendiğini, kaçıncı
  dosyada olduğunu, hızı ve kalan süreyi gösterir; iş bitince **"Klasörü aç"** düğmeli bir bildirim gösterip kapanır. Hata olursa açık kalır ve nedenini yazar.
  Hiçbir dosya çıkarılamadıysa arkada boş klasör bırakmaz. Birden çok dosya seçip sıkıştırınca tek arşiv oluşur (çok sayıda seçim de tek komutla gelir).
- **Windows 11'in yeni menüsü:** menü şimdilik 7-Zip gibi "Daha fazla seçenek göster" altında. Üstteki yeni menüye
  (NanaZip gibi) girmek imzalı bir paket ister; eklenti ve sparse paket hazır, CI'da test sertifikasıyla kurulup
  deneniyor. İmza süreci: [SIGNING.md](SIGNING.md).
- **Explorer'a sürükle:** listeden dosya veya klasörü masaüstüne/Explorer'a sürükleyin; bırakıldığı anda çıkarılır.
- **Dışarıda düzenle:** çift tıklayıp varsayılan programda açtığınız dosyayı kaydedince "Arşivde güncelle" çubuğu çıkar.
- **Görev çubuğu:** etkin işlerin ilerlemesi uygulama düğmesinde görünür (duraklatılınca sarı, hata olunca kırmızı).
- Komut satırından da: `AfuZip.exe --extract-here|--extract-folder|--test|--add|--compress <preset> yol...`

## Arayüz

- **Başlangıç:** dosyayı pencereye bırakın. Arşivse açılır, değilse "Arşiv oluştur" penceresine eklenir. "Arşiv aç",
  "Arşiv oluştur" ve son açılanlar da burada; arşiv açıkken **+** düğmesi bu ekrana döner.
- **Çıkarma:** soldaki dolgulu düğme tek tıkla arşivin yanına çıkarır: seçim yoksa "Tümünü çıkar", varsa "Seçileni çıkar" ya da
  "3 öğeyi çıkar". Dosyalar ortalığa dağılacaksa arşivin adıyla klasör açılır, arşivde zaten tek klasör varsa açılmaz.
  Başka klasör ve öbür seçenekler yanındaki oktadır. Seçili klasörlerin içindekiler de çıkar.
- **Sekmeler:** her arşiv ayrı sekmede; aynı arşiv ikinci kez açılırsa o sekmeye geçilir. Çoklu seçimle veya sürükleyerek birden fazla arşiv açılabilir.
- **Gezinme, Windows Gezgini gibi:** üstte geri, ileri, üst klasör, adres ve arama; altında Çıkar, Ekle, Sil, Test et ve Arşiv
  bilgisi; sağda tek tıkla klasör ağacı, **Kompakt / Normal** görünüm yoğunluğu ve sütun seçimi. Solda klasör ağacı, sağda liste.
  Ağaç açık klasörü izler; geri ya da yukarı gidince içinden çıktığınız klasör seçili kalır.
- **Sütunlar:** ad, değiştirme tarihi, tür ve boyut. Başlığa tıklamak sıralar, başlıkların arasındaki çizgiyi sürüklemek
  genişletir, başlığa sağ tıklamak ya da araç çubuğundaki sütunlar düğmesi sütun açıp kapatır (sıkıştırılmış boyut, oran, yöntem). Dar pencerede ağaç ve az gereken
  sütunlar kendiliğinden gizlenir. Yeniden adlandırma sağ tık menüsünde ve F2'de.
- **Durum çubuğu:** solda öğe sayısı ve seçim, sağda dosya sayısı, açılmış ve arşivdeki boyut. Biten işler ve hatalar üstünde kısa
  bir bildirimle çıkar; bildirimdeki düğme klasörü açar. Biçim, yöntem ve öbür teknik bilgiler "Arşiv bilgisi"ndedir.
- **Ayarlar sekmesi** (Ctrl+, ya da başlık çubuğundaki dişli): tema (sistem, açık, koyu), görünüm yoğunluğu (kompakt, normal), klasör ağacı, varsayılan sıkıştırma,
  oluşturunca arşivi aç, her zaman yeni klasöre çıkar, çıkarınca klasörü aç, sağ tık menüsü, bildirimler.
  `%LOCALAPPDATA%\AfuZip\settings.json` dosyasına yazılır.
- **İç içe arşivler:** arşivdeki bir arşive çift tıklayınca aynı sekmede açılır; breadcrumb `dış.zip › iç.tar › klasör` biçiminde, her parça tıklanabilir.
- **Arama:** arşivin tamamında, Türkçe büyük/küçük harf kurallarıyla.
- **Paralel açma:** SSD'de zip'in dosyaları ve 7z'nin blokları aynı anda açılır; test de öyle. Sabit diskte, ağda ve
  tek bloklu solid arşivde sırayla.
- **Test et:** CRC doğrulaması, hiçbir şey yazılmaz.
- **Sorunlu arşiv uyarısı:** eksik cilt, yarım indirme, hatalı başlık gibi durumlar sessizce geçilmez; sekmenin üstünde uyarı olarak ve arşiv bilgisinde ⚠ ile gösterilir (CLI'da `UYARI:` satırı, `t` komutu hata koduyla döner).
- **Süren işler:** çıkarma, sıkıştırma, test ve düzenleme arka planda yürür. Yarım saniyede bitmeyen iş kendi penceresinde
  o anki dosyayı, dosya sayısını, hızı ve kalan süreyi gösterir; oradan duraklatılır ya da iptal edilir. Görevler ayrı bir okuyucuyla çalışır, sekmede gezinmeyi bekletmez.
- **Parola:** gerektiğinde sorulur. Yanlışsa iş bitmez, yeniden sorulur; "Vazgeç" işi iptal eder. Doğru parola oturum boyunca hatırlanır.
- **Varsayılan uygulamayla açma:** çift tıklanan dosya geçici klasöre çıkarılıp açılır. Programlar ve betikler güvenlik için doğrudan açılmaz.

| Kısayol | İşlev |
| --- | --- |
| Ctrl+O | Arşiv aç |
| Ctrl+N | Arşiv oluştur |
| Del | Seçilenleri arşivden sil (liste odaktayken) |
| F2 | Yeniden adlandır |
| Ctrl+W | Sekmeyi kapat |
| Ctrl+, | Ayarlar |
| Ctrl+F | Arşivde ara |
| Ctrl+E | Buraya akıllı çıkar (seçim varsa seçilenleri) |
| Enter / çift tık | Klasöre gir, iç arşivi aç, dosyayı aç |
| Alt+Sol / Alt+Sağ | Geri / ileri (farenin yan düğmeleri de olur) |
| Alt+Yukarı, Backspace | Üst klasör |
| Harf yazmak | O harflerle başlayan öğeye git (liste odaktayken) |
| Sağ / Sol (ağaçta) | Klasörü aç / kapat |
| Backspace, Alt+↑ | Yukarı (iç arşivin kökündeyse dış arşive döner) |

