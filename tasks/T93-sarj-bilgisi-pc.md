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
