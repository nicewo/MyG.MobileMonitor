model: opus
max_turns: 60
# T93 Şarj gücünü adb olmadan al: protokol ve PC tarafı

Bugün `desktop/MyG.MobileMonitor/Services/ChargeMonitor.cs` gücü yalnız USB + adb ile okuyor. Hedef: eşleşmiş cihaz bağlanınca değeri APK göndersin, PC saatin üstündeki göstergede göstersin; USB hata ayıklama gerekmesin.

## Oku
`Deck/Host/ModeLinkConnection.cs`, `Deck/Host/DeckApiHost.cs`, `Deck/Protocol/` (DeckMessages, DeckCodec, DeckRateLimiter, ReplayGuard), `Services/ChargeMonitor.cs`, `ChargeOverlayWindow.cs`, `App.xaml.cs` (şarj göstergesi), android `deck/ModeLink.java` ve `deck/DeckClient.java` (yalnız okumak için).

## Yapılacak
- Mod bağlantısına (`ModeLinkConnection`, karşılıklı sertifikalı TLS) iki mesaj:
  - PC → cihaz `charge.subscribe` `{ "enabled": true|false }`: "Telefon şarj gücünü göster" ayarı açıkken true. Ayar değişince bağlı cihazlara yeniden gönderilir.
  - Cihaz → PC `charge.report` `{ "ma": int, "mv": int, "level": 0-100, "plugged": bool, "status": "charging|discharging|full|not_charging", "model": string }`. `ma` işareti: + bataryaya giriyor, - bataryadan çıkıyor.
- Eski sürümlerle uyum: eski APK `charge.subscribe` alınca, eski PC `charge.report` alınca bağlantı KOPMAMALI. Bilinmeyen mesajın iki tarafta da ne yaptığını koddan doğrula. Kopuyorsa sürüm/yetenek alanıyla yalnız destekleyen tarafa gönder ve sözleşmeyi `docs/` altındaki uygun belgeye yaz.
- Gelen değer doğrulanır: |ma| ≤ 15000, mv 2500–5000 (batarya voltajı), level 0–100, model en çok 64 karakter. Geçersizse yok say. Cihaz kimliği mesajdan değil sertifikadan alınır.
- Mevcut hız sınırı 2 saniyede bir raporu engellememeli; sınırı genel olarak gevşetme.
- Kaynakları birleştir: APK raporu ve adb aynı göstergeye gider. Aynı model iki kaynaktan geliyorsa tek satır göster, APK raporu öncelikli; port türü bilgisi adb'den gelmeye devam etsin. Aynı modelden iki farklı cihaz bağlıysa ikisi de görünsün.
- 8 saniye rapor gelmeyince ya da bağlantı kapanınca satır kalkar. adb yoksa ya da kapalıysa APK raporu tek başına çalışır.
- Fişte olmayan cihazda harcama eksi gösterilir (`-1,8 W`), şarj olan mevcut biçimde kalır.
- Birim testleri: mesaj ayrıştırma ve sınırlar, kaynak birleştirme, zaman aşımı, ayar kapalıyken abonelik.

`ShowChargeOverlay` varsayılanı kapalı kalır. Android koduna bu görevde DOKUNMA. Telefondan gelen değerler diske yazılmaz.

## Bitti sayılır
`build.ps1` 0 ile çıkar (runner çalıştırır).


## Result (2026-12-27 20:26, opus)
Local build: build.ps1 ok

STATUS: SUCCESS
Files changed:
- `desktop/MyG.MobileMonitor/`: `Deck/Protocol/DeckMessages.cs`, `Deck/Host/ModeLinkConnection.cs`, `Deck/Host/DeckApiHost.cs`, `Deck/DeckService.cs`, `Services/ChargeMonitor.cs`, `Services/ChargeBoard.cs` (yeni), `ChargeOverlayWindow.cs`, `App.xaml.cs`, `MainWindow.xaml` (yalnız ipucu metni)
- `desktop/MyG.MobileMonitor.Tests/`: `ChargeBoardTests.cs` (yeni), `DeckApiHostTests.cs`
- `docs/MYG-MOBILEMONITOR-BACKEND-PLAN.md` (7.1, mesaj sözleşmesi)
Build/Test: `dotnet build desktop/MyG.MobileMonitor.slnx` 0 hata. Test derlemesi doğrudan çalıştırıldı: 188/188 geçti. `build.ps1` not run (izin verilmedi), Android derlemesi de bu yüzden denetlenmedi; Android koduna dokunulmadı.
Remaining:
- Gerçek telefon ve gösterge penceresi: donanimda dogrulanmadi. APK tarafı T94'te.
- T94 için: APK, `charge.subscribe enabled=true` almadan rapor göndermemeli. Eski PC bilinmeyen mesajda bağlantıyı koparmıyor ama `error` dönüyor; APK bunu süren mod isteğinin reddi sayıyor.
- Rapor ile adb arasında ortak kimlik yok. Model aynı ve pil farkı en çok 5 puansa tek satır gösteriliyor. Biri yalnız adb'de, diğeri yalnız APK'da olan, pili yakın iki aynı model cihaz tek satıra düşer.
- Göstergede ondalık ayırıcı artık hep virgül; önceden bu PC'de nokta çıkıyordu.
