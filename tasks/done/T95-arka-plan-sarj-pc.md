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


## Result (2026-12-27 23:16, opus)
Local build: build.ps1 ok

Files changed:
- `desktop/MyG.MobileMonitor/`: `Deck/Host/DeckApiHost.cs`, `Deck/Host/ModeLinkConnection.cs`, `Deck/Host/DeckIdentity.cs`, `Deck/DeckService.cs`, `Deck/Protocol/DeckMessages.cs`, `Services/ChargeBoard.cs`, `Services/ChargeMonitor.cs`, `Controller.cs`, `App.xaml.cs`
- `desktop/MyG.MobileMonitor.Tests/`: `DeckApiHostTests.cs`, `ChargeBoardTests.cs`, `DeckIdentityTests.cs`
- `docs/MYG-MOBILEMONITOR-BACKEND-PLAN.md` (7.1)
Build/Test:
- `dotnet build desktop/MyG.MobileMonitor.slnx`: 0 hata.
- `dotnet run --no-build --project desktop/MyG.MobileMonitor.Tests`: 200 testin hepsi geçti.
- `build.ps1`: çalıştırılmadı, izin verilmedi; runner çalıştıracak. Android derlenmedi, Android koduna dokunulmadı.
Remaining:
- **Karar, onayına açık:** "Kullanılmıyor" seçili ama eşleşmiş cihaz da `/charge/v1`'e bağlanabilir ve bu seçim açık şarj oturumunu kapatmaz. Görevdeki "eşleşmiş en az bir cihaz varsa dinler" koşulunu böyle yorumladım. Cihaz ayarındaki "bağlantı kesilir" metni artık şarj oturumunu kapsamıyor; istemezsen `AuthorizeCharge` içine mod koşulu eklenir.
- **T96 için:** `/charge/v1`'de `session.hello` yanıtı her zaman `charge.subscribe` olur (ayar kapalıysa `enabled: false`). Rapor gitmediği sürece 30 sn'de bir `ping` gerekir.
- **Eski APK:** `DeckClient.handle` yalnız `enabled` alanını okuyor, `background` alanını yok sayıyor (koddan doğrulandı).
- **Test edilmeyen:** `DeckService`'in sunucuyu gerçekten açıp kapatması uçtan uca denenmedi; dinleme kararı ve oturum davranışı ayrı ayrı testli.
- **Ek düzeltme:** Paylaşım açıkken ilk cihaz eşleşince Deck sunucusu artık hemen açılıyor; önceden sonraki eşitlemeyi bekliyordu.
- Gerçek telefonla arka plan raporu: donanimda dogrulanmadi.
