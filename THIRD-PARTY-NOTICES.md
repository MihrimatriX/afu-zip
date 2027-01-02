# Üçüncü taraf bileşenler

AFU Zip'in kendi kodu [MIT lisansı](LICENSE) ile dağıtılır. Aşağıdaki bileşenler kendi lisanslarıyla gelir.

## Uygulamayla dağıtılan

### Arşiv motorları

| Bileşen | Lisans | Not |
| --- | --- | --- |
| [7-Zip](https://www.7-zip.org/) 26.06 (`7z.dll`) | GNU LGPL 2.1 veya sonrası, BSD 3-clause, unRAR kısıtı | Resmî paketten (`github.com/ip7z/7zip`, SHA-256 `tools/fetch-engine.ps1`'de sabit) değiştirilmeden alınır ve ayrı bir DLL olarak dinamik yüklenir; kullanıcı onu başka bir 7z.dll ile değiştirebilir. Lisans metni paketle birlikte `7-Zip-License.txt` olarak gelir; kaynak kodu [7-zip.org](https://www.7-zip.org/download.html) ve [ip7z/7zip](https://github.com/ip7z/7zip) adreslerindedir. Depoda yer almaz. |
| unRAR kodu (7-Zip içinde) | unRAR lisansı | RAR arşivleri yalnızca okunur. unRAR lisansı, kodun RAR sıkıştırma algoritmasını yeniden oluşturmak için kullanılmasını yasaklar; AFU Zip RAR oluşturmaz. |
| [7-Zip ZS](https://github.com/mcmilk/7-Zip-zstd) 26.05-v1.5.7-R1 (`7z-zs.dll`) | GNU LGPL 2.1 veya sonrası, BSD 3-clause, unRAR kısıtı | Resmî paketteki `7z.dll`; içeriği değiştirilmeden, yalnızca adı `7z-zs.dll` yapılarak alınır (SHA-256 `tools/fetch-engine.ps1`'de sabit). Ayrı bir DLL olarak dinamik yüklenir ve başka bir sürümle değiştirilebilir. Lisans metni `7-Zip-ZS-License.txt`; kaynak kodu [mcmilk/7-Zip-zstd](https://github.com/mcmilk/7-Zip-zstd). Depoda yer almaz. |
| Zstandard, Brotli, LZ4, LZ5, Lizard, Fast LZMA2 (7-Zip ZS içinde) | BSD ve MIT türü lisanslar | Metinleri pakette `7-Zip-ZS-codecs.txt` olarak gelir ([licenses/](licenses/7-Zip-ZS-codecs.txt)). |
| [zpaqfranz](https://github.com/fcorbelli/zpaqfranz) 67.1 (`zpaqfranz.exe`) | MIT | Matt Mahoney'nin kamu malı ZPAQ standardının modern uygulaması. Resmî paketten SHA-256 doğrulamasıyla alınır (`tools/fetch-engine.ps1`). Lisans metni pakette `zpaqfranz-License.txt` olarak gelir ([licenses/](licenses/zpaqfranz-License.txt)). |

### Yazı tipi

| Bileşen | Lisans | Not |
| --- | --- | --- |
| [Bricolage Grotesque](https://github.com/ateliertriay/bricolage) (`tools/fonts/BricolageGrotesque.ttf`) | SIL Open Font License 1.1 | Yalnızca depodadır: `docs/assets/og.png` çizilirken kullanılır, uygulamaya ve paketlere girmez. [google/fonts](https://github.com/google/fonts/tree/main/ofl/bricolagegrotesque) deposundan değiştirilmeden alındı. Lisans metni yanındaki `BricolageGrotesque-OFL.txt` dosyasında. |

### .NET paketleri

| Paket | Lisans |
| --- | --- |
| [Microsoft.WindowsAppSDK](https://github.com/microsoft/WindowsAppSDK) | MIT |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MIT |
| [Microsoft.Extensions.Hosting](https://github.com/dotnet/runtime) | MIT |
| [System.IO.Hashing](https://github.com/dotnet/runtime) | MIT |
| [System.CommandLine](https://github.com/dotnet/command-line-api) | MIT |

## Yalnızca geliştirme ve test

| Paket | Lisans |
| --- | --- |
| [xUnit.net v3](https://github.com/xunit/xunit) | Apache 2.0 |
| [Microsoft.NET.Test.Sdk](https://github.com/microsoft/vstest) | MIT |
| [Microsoft.Windows.SDK.BuildTools](https://www.nuget.org/packages/Microsoft.Windows.SDK.BuildTools) | Microsoft yazılım lisansı |

Tam lisans metinleri her paketin kendi deposunda ve NuGet paketinin içindedir.
