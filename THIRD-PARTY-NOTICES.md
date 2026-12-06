# Üçüncü taraf bileşenler

AFU Zip'in kendi kodu [MIT lisansı](LICENSE) ile dağıtılır. Aşağıdaki bileşenler kendi lisanslarıyla gelir.

## Uygulamayla dağıtılan

### 7-Zip motoru

| Bileşen | Lisans | Not |
| --- | --- | --- |
| [7-Zip](https://www.7-zip.org/) 26.06 (`7z.dll`) | GNU LGPL 2.1 veya sonrası, BSD 3-clause, unRAR kısıtı | Resmî paketten (`github.com/ip7z/7zip`, SHA-256 `tools/fetch-engine.ps1`'de sabit) değiştirilmeden alınır ve ayrı bir DLL olarak dinamik yüklenir; kullanıcı onu başka bir 7z.dll ile değiştirebilir. Lisans metni paketle birlikte `7-Zip-License.txt` olarak gelir; kaynak kodu [7-zip.org](https://www.7-zip.org/download.html) ve [ip7z/7zip](https://github.com/ip7z/7zip) adreslerindedir. Depoda yer almaz. |
| unRAR kodu (7-Zip içinde) | unRAR lisansı | RAR arşivleri yalnızca okunur. unRAR lisansı, kodun RAR sıkıştırma algoritmasını yeniden oluşturmak için kullanılmasını yasaklar; AFU Zip RAR oluşturmaz. |

Bilgisayarda [7-Zip ZS](https://github.com/mcmilk/7-Zip-zstd) kuruluysa onun 7z.dll'i de kullanılabilir; o kopya AFU Zip ile dağıtılmaz.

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
