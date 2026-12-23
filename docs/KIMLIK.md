# AFU Zip kimliği

Arayüze, belgelere ya da siteye bir şey ekleyen herkes için: AFU Zip nasıl görünür, nasıl konuşur ve bir ekran ne zaman
bitmiş sayılır.

**Söz:** Aç, çıkar, sıkıştır.

## İlkeler

1. **En sık yapılan iş tek tıktır.** Arşiv açıkken dolgulu düğme çıkarır; klasör sormaz, dosyaları ortalığa saçmaz.
2. **Yöntem değil sonuç gösterilir.** Kullanıcı "LZMA2 9" değil "≈ 138 MB · 22 sn" görür. Yöntem, sözlük ve iş
   parçacığı "Gelişmiş ayarlar"da ve "Arşiv bilgisi"ndedir.
3. **Süren iş ne yaptığını gösterir:** hangi dosyada, kaçıncı dosyada, ne kadar kaldı. "Lütfen bekleyin" yazılmaz.
4. **Her iş nerede bittiğini söyler.** Sonuç bir cümle ve bir düğmedir: "312 dosya çıkarıldı." → "Klasörü aç".
5. **Geri alınamayan iş önceden söylenir**, kararın verildiği yerde: üzerine yazma uyarısı dosya adının hemen altındadır.
6. **Kapalı düğme nedenini söyler.** "Oluştur" basılamıyorsa nedeni aynı ekranda, kaydırmadan görünür.
7. **Vazgeçmek hata değildir.** Parola sorusunda "Vazgeç" kırmızı kutu açmaz. Yanlış parola işi bitirmez, yeniden sorulur.

## Uygulama Windows gibidir

AFU Zip'i açan kişi yeni bir arayüz öğrenmez: arşiv, Windows Gezgini'ndeki bir klasör gibi görünür ve gezilir.

- **Düzen:** gezinme (geri, ileri, yukarı, adres, arama) · komutlar · klasör ağacı ve liste · durum çubuğu.
- **Renk:** yalnızca WinUI tema kaynakları. Vurgu rengi kullanıcının Windows'ta seçtiğidir. Sayfalarda onaltılık renk kodu
  yazılmaz; böylece açık, koyu ve yüksek karşıtlık temaları kendiliğinden doğru çalışır.
- **Yazı:** Windows'un yazısı (Segoe UI Variable) ve WinUI'nin hazır biçimleri. 12 boyutundaki soluk yazı nottur; asıl bilgi
  not olarak yazılmaz.
- **Simge:** dosya ve klasör simgeleri, tür adları Windows'tan gelir; komutlar Segoe Fluent Icons kullanır.
- **Çizgi:** ağaçta her üst klasörün okunun altından bir kılavuz çizgisi iner, satırlar arasında kopmaz. Sütun başlıklarının
  arasındaki çizgi görünür ve sürüklenir. Başka süs çizgisi yoktur.
- **İlerleme:** WinUI'nin çubuğu. Altında o anki dosya (simgesi, adı, soluk klasörü), onun altında tek satır:
  "%42 · 45 / 312 dosya · 85 MB/sn · 12 sn kaldı". Yarım saniyede biten iş için pencere açılmaz.
- Bir ekranda tek ana (dolgulu) düğme bulunur. Silme gibi yıkıcı işlerde ana düğme "Vazgeç"tir.

## Logo, simgeler ve site

Kimliğin rengi ve yazısı buradadır, uygulamanın içinde değil. Simgede açılmış bir fermuar "A" çizer.

| Ad | Renk | Kullanım |
| --- | --- | --- |
| Kobalt | `#2457E6` | Simgenin zemini, sitedeki düğme ve bağlantılar |
| Pirinç | `#C8922A` | Fermuar ve arşiv dosyası simgesi. Tek başına bilgi taşımaz: açık zeminde karşıtlığı 2,6'dır |

Başlık yazısı Bricolage Grotesque'tir (site ve `og.png`).

## Dil

Kısa, sakin, "siz" diliyle. Uygulama ne olduğunu ve ne yapılacağını söyler; kendinden söz etmez.

| Bunu yazın | Bunu değil | Neden |
| --- | --- | --- |
| Çıkar | Ayıkla, dışa aktar, extract | Menüde, düğmede ve bildirimde aynı sözcük |
| Arşiv oluştur, sıkıştır | Paketle | |
| Sıkıştırma: Hızlı, Dengeli, Maksimum… | Preset, profil, amaç | Listenin adı "Sıkıştırma"dır |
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
| `src/AfuZip.App/Themes/Styles.xaml` | Not yazısı, simge düğmesi ve satır biçimleri; renk tanımlamaz |
| `src/AfuZip.App/Services/FileIcons.cs` | Dosya simgeleri ve tür adları (Windows'tan) |
| `src/AfuZip.App/Services/Dialogs.cs` | Bütün diyalogların teması ve sırası |
| `tools/fonts/` | Bricolage Grotesque (SIL OFL 1.1); yalnızca `og.png` çizilirken kullanılır, uygulamaya girmez |
