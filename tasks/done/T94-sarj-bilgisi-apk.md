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


## Result (2026-12-27 20:28, opus)
Local build: build.ps1 ok

STATUS: SUCCESS
Files changed:
- `android/app/src/main/java/com/limelight/deck/`: `ChargeCurrent.java` (yeni, saf birim/işaret kuralı), `ChargeReporter.java` (yeni, 2 sn zamanlayıcı ve okuma), `ModeLink.java`, `DeckClient.java`
- `android/app/src/main/java/com/limelight/AppView.java` (`ModeLink.start` artık `Context` alıyor)
- `android/app/src/test/java/com/limelight/deck/`: `ChargeCurrentTest.java` (yeni), `ChargeReporterTest.java` (yeni)
Build/Test: not run. `build.ps1` ve Gradle test komutu izin istedi, bu yüzden kod henüz derlenmedi.
Remaining:
- `build.ps1` Android testlerini derlemiyor ve çalıştırmıyor. Yeni testler için `android` klasöründe: `gradlew.bat testNonRoot_gameDebugUnitTest --tests "com.limelight.deck.*"`
- Gerçek cihazda akım okuma, işaret öğrenme ve yayın açıkken raporun sürmesi: donanimda dogrulanmadi.
- `build.gradle` minSdk 21 (Android 5.0), yani bu APK Android 4.4 cihaza kurulmaz. API 21 koruması yine de kondu.
- İşaretin öğrenilmesi için cihazın PC'ye bağlı ve abonelik açıkken yaklaşık 20 sn fişsiz kalması gerekir. O zamana kadar şarj olurken gelen eksi değer artıya çevrilir, bu yüzden fişteyken pilin azaldığı durum şarj gibi görünebilir.
