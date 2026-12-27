model: opus
max_turns: 70
# T96 Arka plan şarj bağlantısı: APK tarafı

T95 bitmiş olmalı (`tasks/done/T95-arka-plan-sarj-pc.md`); yoksa BLOCKED yaz. Sözleşme `docs/MYG-MOBILEMONITOR-BACKEND-PLAN.md` 7.1'de.

## Oku
`deck/ModeLink.java`, `deck/DeckClient.java`, `deck/ChargeReporter.java`, `deck/ChargeCurrent.java`, `AppView.java` (ensureModeLink, onStop), `computers/ComputerManagerService.java` (kayıtlı PC'ler, adres bulma), ayarlar ekranı, `AndroidManifest.xml`.

## 1. Arka plan servisi
- `ChargeLinkService`: ön plan servisi, `/charge/v1` oturumunu açık tutar. Tür `specialUse` (gereken izin ve `PROPERTY_SPECIAL_USE_FGS_SUBTYPE`), Android 14 altı için uygun koruma. Bildirim sessiz, en düşük önemde: "Şarj bilgisi PC'ye gönderiliyor" ve "Kapat".
- Kendiliğinden başlar: PC `charge.subscribe` içinde `background: true` ve `enabled: true` gönderdiyse o PC (kimlik, son adres) saklanır ve servis UYGULAMA ÖNDEYKEN başlatılır. Kullanıcı gizli bir anahtar aramak zorunda kalmamalı. Ayarlar'da "Şarjı arka planda PC'ye gönder" anahtarı, varsayılan AÇIK. "Kapat" bu ayarı kapatır.
- Android arka plandan servis başlatmayı engeller: `onStop` içinde başlatma. Telefon yeniden başlayınca (`BOOT_COMPLETED`) ve uygulama güncellenince (`MY_PACKAGE_REPLACED`) yeniden başlat; başlatılamazsa çökme, bir sonraki açılışta dene.
- Bildirim izni yoksa servis yine çalışmalı; izni uygulama öndeyken bir kez iste, ısrar etme.
- `/mode/v1` bağlıyken rapor oradan gider, servis raporu durdurur (oturum açık kalabilir). Uygulama arka plana geçince en geç 5 sn içinde servis devralır.
- Rapor aralığı: ekran açık 5 sn; ekran kapalı ve fişte 15 sn; ekran kapalı ve fişsiz rapor yok, oturum kapanır, ekran açılınca ya da fiş takılınca (çalışan servise kayıtlı alıcı) yeniden bağlanır. Wake lock yalnız ekran kapalı ve fişteyken, süre sınırlı. Fiş durumu değişince beklemeden bir rapor gönder.
- Yeniden bağlanma: 5 sn, 15 sn, 60 sn, sonra 5 dk. `ConnectivityManager` ağ geri geldiğinde ve ekran açıldığında bekleme sıfırlanır. Mobil veride deneme yapma. PC'nin adresi değiştiyse kayıtlı PC'yi mDNS ile yeniden bul; sertifika sabitlemesi aynen kalır.
- Servis hiçbir ekran açmaz, mod değiştirmez, yayın başlatmaz. PC abonelikte `enabled: false` gönderirse servis durur; uygulama açıldığında yeniden değerlendirilir. Eşleşme kaldırılmışsa (403) saklanan PC silinir ve servis durur.

## 2. Akım yönü
`ChargeCurrent` kuralını `D:\Github\MyG.PowerAnalyzer\app\src\main\java\com\myg\poweranalyzer\Analiz.kt` içindeki güncel `AkimCozucu` ile aynı yap (salt okunur; oradaki testleri de Java'ya taşı): yön yalnız güçlü şarjdan (≥1500 mA, 5 ölçüm) ve fişsiz kullanımdan (ilk 20 ölçüm atlanır, 10 aynı işaret) öğrenilir; zayıf USB kanıt değildir; ikisi aynı işaretse yön şarj durumundan alınır; fişsiz değer her zaman eksidir. Eski tercih anahtarını (`inverted`) kullanma.

## 3. Test
Saf sınıflara ayır ve JUnit yaz: servis çalışmalı mı kararı, rapor aralığı, yeniden bağlanma beklemesi, hangi oturumun raporlayacağı, akım yönü. `ChargeOverlay` ve `BatterySaver` davranışını değiştirme. API 21 korumaları kalsın.

Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır; Android tarafını yalnız derler, testleri koşmaz. Testlerin koşulmadığını sonuca yaz). Cihazda görülmeyeni "donanimda dogrulanmadi" diye yaz.
