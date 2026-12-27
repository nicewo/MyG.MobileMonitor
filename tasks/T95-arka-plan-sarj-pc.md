model: opus
max_turns: 60
# T95 Arka plan şarj bağlantısı: PC tarafı

Kullanıcı telefonu ikinci ekran ya da Deck olarak kullanmadan, MobileMonitor telefonda kapalı/arka plandayken de şarj gücünü PC'de görmek istiyor. Bugün rapor `/mode/v1` oturumundan gidiyor; uygulama arka plana geçince o oturum kapanıyor (`AppView.onStop`), öyle kalmalı.

## Oku
`Deck/Host/DeckApiHost.cs`, `Deck/Host/ModeLinkConnection.cs`, `Deck/DeckService.cs`, `Deck/Protocol/`, `Services/ChargeBoard.cs`, `Controller.cs` (CanUpdateQuietly, cihaz listesi), `docs/MYG-MOBILEMONITOR-BACKEND-PLAN.md` 7.1.

## Yapılacak
- Yeni yol `/charge/v1`: aynı port ve karşılıklı sertifikalı TLS, yetki `AuthorizeModeLink` ile aynı eşleşme kaydından. Bu oturumda yalnız `charge.subscribe` (PC → cihaz) ve `charge.report` (cihaz → PC) vardır; mod, profil, telemetri, komut YOK. Doğrulama ve hız sınırı `/mode/v1` ile aynı.
- Bu oturum "kullanılan cihaz" SAYILMAZ: mod ve cihaz kartı durumu değişmez, `HasClients` ve sessiz güncelleme kararını etkilemez, yayın motorunu ya da sanal ekranı başlatmaz, bağlantı bildirimi çıkarmaz. Bağlantı sınırında ayrı sayılır; cihaz başına en çok 1, yenisi eskisinin yerine geçer.
- "Telefon şarj gücünü göster" açıksa ve eşleşmiş en az bir cihaz varsa Deck sunucusu dinler (paylaşım kapalı olsa da). Ayar kapanınca, başka neden yoksa durur. Eşleşme kaldırılınca o cihazın oturumu hemen kapanır.
- Yetenek bildirimi: `/mode/v1` üzerindeki `charge.subscribe` yüküne `"background": true` eklenir. Eski APK'nın bu fazla alanı yok saydığını koddan doğrula. APK `/charge/v1`'i yalnız bunu gördüyse dener; eski PC bilinmeyen yolu Deck yetkisiyle değerlendirdiği için körlemesine denenmemeli.
- `ChargeBoard`: aynı cihaz iki oturumdan rapor verebilir. Biri kapanınca, diğeri açıksa satır silinmez. Zaman aşımı arka plan raporu aralığına uymalı (aşağıda 5 sn); titreme olmamalı.
- Belgede 7.1'e kısa sözleşme ekle: arka plan rapor aralığı 5 sn, ekran kapalı ve fişteyken 15 sn. Zaman aşımı bu yola göre (ör. 40 sn).
- Testler: yol yetkisi (eşleşmemiş 403), izin verilmeyen mesaj, HasClients etkilenmez, iki oturum birden, ayar aç/kapat, zaman aşımı.

Android koduna DOKUNMA. Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır).
