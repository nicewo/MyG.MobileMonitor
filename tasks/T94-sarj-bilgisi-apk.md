model: opus
max_turns: 50
# T94 Şarj gücünü APK'dan PC'ye gönder

T93 bitmiş olmalı (`tasks/done/T93-sarj-bilgisi-pc.md`); yoksa BLOCKED yaz. Mesaj sözleşmesi oradaki belgede ve PC kodunda; aynısını uygula.

## Oku
`android/app/src/main/java/com/limelight/deck/ModeLink.java`, `deck/DeckClient.java`, `utils/BatterySaver.java`, `utils/ChargeOverlay.java`, T93'ün PC tarafındaki mesaj sınıfları.

## Yapılacak
- `ModeLink` bağlıyken ve PC `charge.subscribe enabled=true` gönderdiyse 2 saniyede bir `charge.report` gönder. Abonelik kapanınca, bağlantı kopunca ya da `stop()` çağrılınca zamanlayıcı durur. Yayın ekranı açıkken de sürmeli.
- Okuma root ve adb olmadan: `BatteryManager.BATTERY_PROPERTY_CURRENT_NOW` + `ACTION_BATTERY_CHANGED`.
- Birim ve işaret üreticiye göre değişir. `D:\Github\MyG.PowerAnalyzer` içindeki kural geçerli, Java'ya uyarla:
  - Şimdiye dek görülen en büyük |değer| 20000'in altındaysa birim mA, değilse µA.
  - Fişte değilken art arda 10 ölçümde değer artıysa cihaz ters işaret kullanıyor demektir; sakla ve çevir. Öğrenilmemişse şarj olurken eksi değeri çevir.
  - Değer yoksa (`Integer.MIN_VALUE`, `Long.MIN_VALUE`) rapor gönderme.
- Wake lock alma. Eski PC sürümünde (abonelik gelmez) hiçbir şey gönderme.
- Bu dönüşüm kuralını saf bir sınıfa koy ve JUnit testi yaz. `ChargeOverlay` ve `BatterySaver` davranışını değiştirme.

Uygulama minSdk'sı eski tabletleri de kapsıyor (Android 4.4 cihaz var): API düzeyi korumalarını koy.

## Bitti sayılır
`build.ps1` 0 ile çıkar (runner çalıştırır; masaüstü ve Android derlemesini denetler). Cihazda denenmediyse sonuçta "donanimda dogrulanmadi" yaz.
