# Güvenlik

AFU Zip güvenilmeyen arşivleri açar; çıkarma sırasında dosya sisteminin dışına yazma (zip slip), aşırı genişleme
(zip bomb), aygıt adları ve gizli veri akışları gibi durumlara karşı korumalıdır. Bu korumaları aşan bir arşiv ya da
başka bir açık bulursanız lütfen herkese açık issue açmayın.

## Bildirim

GitHub'ın özel bildirim formunu kullanın: [Report a vulnerability](https://github.com/MihrimatriX/afu-zip/security/advisories/new).
Mümkünse sorunu tetikleyen arşivi (ya da onu üreten betiği), beklenen ve gerçekleşen davranışı ve AFU Zip sürümünü ekleyin.

Bildirimler birkaç gün içinde yanıtlanır; düzeltme yayınlanınca bildiren kişi, isterse, sürüm notlarında anılır.

## Kapsam

- AFU Zip'in kendi kodu: çıkarma oturumu, yol denetimi, motor köprüsü, Explorer eklentisi, kurulum programı.
- 7z.dll'in kendisindeki açıklar 7-Zip'e aittir; [7-zip.org](https://www.7-zip.org/) üzerinden bildirin. AFU Zip
  düzeltilmiş 7-Zip sürümüne `tools/fetch-engine.ps1` içindeki sürüm ve hash'leri güncelleyerek geçer.

## Desteklenen sürümler

Yalnızca en son sürüm güvenlik düzeltmesi alır.
