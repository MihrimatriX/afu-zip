# AFU Zip kimliği

Arayüze, belgelere ya da siteye bir şey ekleyen herkes için: AFU Zip nasıl görünür, nasıl konuşur ve bir ekran ne zaman
bitmiş sayılır.

**Söz:** Aç, çıkar, sıkıştır.

## İlkeler

1. **En sık yapılan iş tek tıktır.** Arşiv açıkken büyük mavi düğme çıkarır; klasör sormaz, dosyaları ortalığa saçmaz.
2. **Yöntem değil sonuç gösterilir.** Kullanıcı "LZMA2 9" değil "≈ 138 MB · 22 sn" görür. Yöntem, sözlük ve iş
   parçacığı "Gelişmiş ayarlar"da ve "Arşiv bilgisi"ndedir.
3. **Her iş nerede bittiğini söyler.** Sonuç bir cümle ve bir düğmedir: "312 dosya çıkarıldı." → "Klasörü aç".
4. **Geri alınamayan iş önceden söylenir**, kararın verildiği yerde: üzerine yazma uyarısı dosya adının hemen altındadır.
5. **Kapalı düğme nedenini söyler.** "Oluştur" basılamıyorsa nedeni aynı ekranda, kaydırmadan görünür.
6. **Vazgeçmek hata değildir.** Parola sorusunda "Vazgeç" kırmızı kutu açmaz. Yanlış parola işi bitirmez, yeniden sorulur.

## Fermuar

Uygulamanın tek süsü ve ilerleme çubuğudur. Simgede açılmış fermuar bir "A" çizer.

| Durum | Görünüş |
| --- | --- |
| Sıkıştırma, düzenleme | Sürgü ilerledikçe dişler kapanır |
| Çıkarma | Sürgü ilerledikçe dişler açılır |
| Test | Kapalı fermuarın üstünden sürgü geçer |
| Duraklatıldı, sırada, iptal | Soluk |
| Hata | Sürgü durduğu yerde kalır, dişler kırmızı |

- Yalnızca gerçek ilerleme ve başlangıç ekranı için kullanılır; ayraç ya da süs olarak kullanılmaz.
- Yanında her zaman yüzde yazar. Bilgi yalnızca renkle ya da biçimle verilmez.
- Windows'ta animasyonlar kapalıysa sürgü kaymaz, atlar.
- Uygulamada `Controls/ZipperBar`, simgelerde `tools/brand-assets.ps1` çizer.

## Renk

| Ad | Açık | Koyu | Anlamı |
| --- | --- | --- | --- |
| Kobalt | `#2457E6` | `#3F6CF2` | Basılabilen şey: ana düğme, seçim, bağlantı, sürgü |
| Pirinç | `#C8922A` | `#E2AE4A` | Arşivin kendisi ve tamamlanan ilerleme |
| Zemin | `#F6F8FC` / `#FFFFFF` | `#1B2531` / `#141C26` | Komut satırı / içerik |

- Bir ekranda tek ana (kobalt dolgulu) düğme bulunur. Silme gibi yıkıcı işlerde ana düğme "Vazgeç"tir.
- Pirinç düğmelerde kullanılmaz ve tek başına bilgi taşımaz: açık zeminde karşıtlığı 2,6'dır.
- Beyaz metnin karşıtlığı kobaltta 5,9 (açık) ve 4,5 (koyu). Yeni bir metin rengi en az 4,5 olmalı.
- Yüksek karşıtlık temasında marka renkleri kullanılmaz; renkler Windows'undur.
- Renkler yalnızca `Themes/Brand.xaml` içinde tanımlanır. Sayfalarda onaltılık renk kodu yazılmaz.

## Yazı

- **Başlıklar:** Bricolage Grotesque, yarı kalın: 28 (ekran), 20 (pencere ve iş adı), 15 (bölüm ve kart).
- **Gövde:** Windows'un kendi yazısı (Segoe UI Variable). Liste, form ve düğmeler Windows gibi görünür.
- **Not:** 12, ikincil renk. Asıl bilgi not olarak yazılmaz.

## Dil

Kısa, sakin, "siz" diliyle. Uygulama ne olduğunu ve ne yapılacağını söyler; kendinden söz etmez.

| Bunu yazın | Bunu değil | Neden |
| --- | --- | --- |
| Çıkar | Ayıkla, dışa aktar, extract | Menüde, düğmede ve bildirimde aynı sözcük |
| Arşiv oluştur, sıkıştır | Paketle | |
| Amaç | Preset, profil | |
| Parçalara böl | Volume, cilt | Belgelerde "ciltli arşiv" geçebilir |
| Klasör | Dizin | |
| 43 dosya çıkarıldı. | İşlem başarıyla tamamlandı! | Sonuç sayıyla söylenir |
| Zip parolasında Türkçe harf olamaz. Başka bir parola yazın ya da 7z seçin. | Hata 0x80070057 | Neden ve çıkış yolu birlikte |

- Düğmeler eylemdir ("Klasörü aç"), "Tamam" yalnızca bilgi penceresini kapatır.
- Görev adları isimdir ("Çıkarma: proje.7z"); böylece iş bitince de doğru kalır.
- Hata iletisinde teknik ayrıntı gerekiyorsa sona yazılır.
- Dosya yolunun tamamı ipucunda (tooltip) durur, iletide yalnızca ad geçer.

## Bir ekran bitmiş sayılmadan önce

- Açık, koyu ve yüksek karşıtlık temasında; 620 piksel genişlikte bakıldı.
- Yalnızca klavyeyle kullanılabiliyor; ilk odak en olası adımda.
- Boş, çalışıyor, bitti, hata ve iptal durumlarının hepsi var.
- Simge düğmelerinin adı (`AutomationProperties.Name`) ve ipucu var.
- Metinler yukarıdaki tabloya uyuyor.

## Dosyalar

| Dosya | İçerik |
| --- | --- |
| `docs/assets/logo.svg` | Logo; ölçülerin aslı |
| `tools/brand-assets.ps1` | Uygulama ve arşiv simgeleri, Windows 11 menü paketinin logoları, `og.png` |
| `src/AfuZip.App/Themes/Brand.xaml` | Renkler, yazı biçimleri, satır biçimleri |
| `src/AfuZip.App/Controls/ZipperBar.xaml` | Fermuar |
| `src/AfuZip.App/Services/Dialogs.cs` | Bütün pencerelerin ortak başlığı ve teması |
| `src/AfuZip.App/Assets/Fonts/` | Bricolage Grotesque (SIL OFL 1.1) |
