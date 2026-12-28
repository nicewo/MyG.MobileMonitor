# MyG MobileMonitor — Backend Uygulama Planı

Hedef mimari: `MYG-MOBILEMONITOR-ARCHITECTURE.md`. Bu dosya gerçek kod tabanına göre uyarlanmış faz planı ve ilerleme kaydıdır.

## Mevcut koddan doğrulanan bulgular (Faz 0)

| Konu | Bulgu | Risk |
|---|---|---|
| `Controller.RefreshDevicesAsync()` | Her 3 sn'lik yoklamada izin/sanal ekranı farklı tüm cihazlara `ConfigureAsMonitorAsync` uyguluyordu | Liste yenileme yan etkili; kullanıcı izni olmadan yapılandırma |
| `UsbLink.TickAsync()` | USB'de ADB yetkili **her** cihaza sormadan APK kurulumu, tethering ve OTP eşleştirme | Keşif = otomatik eşleştirme |
| `Controller.RenameAsync()` | Ad değişikliği `ConfigureAsMonitorAsync` ile yapılıyordu | Ad değiştirmek izinleri ve do/undo komutlarını sıfırlıyordu |
| `api/clients/list` | `named_certs`: uuid, perm, always_use_virtual_display, display_mode, do/undo ve gerçek `connected` (RTSP oturumu) | — (durum gösterimi için gerçek kaynak) |
| Cihaz kimliği | Motor eşleştirmede `uuid` atar; her bağlantıda istemci sertifikasıyla eşlenir | IP/ad kimlik değildir |
| Test | Test projesi yoktu | — |

## Fazlar

| Faz | Kapsam | Durum |
|---|---|---|
| 1 | Güvenli cihaz envanteri: salt okunur yenileme, `DeviceProfile` + sürümlü `devices.json`, geriye uyumlu migration, kullanıcı başlatmalı eşleştirme penceresi, USB onayı, açık "Monitör olarak kur", izin koruyan ad değiştirme, eşleşme iptalinde profil silme, test projesi + CI | **Tamamlandı** |
| 2 | Keşif: Windows tarafında USB/ADB olaylarından `Discovered` listesi (eşleşmemiş), Android'de mevcut mDNS ile; manuel yenileme; keşif listesi ile eşleşmiş liste ayrımı (UI) | **PC tamamlandı** (Android dokunulmadı) |
| 3 | Profil ve politika: cihaz detay paneli (mod, otomatik başlat, yeniden bağlan, transport); `DevicePolicyService` (tüm koşullar sağlanmadan auto-start yok); USB bilinen cihaz otomatik bağlantısının profile bağlanması; sınırlı backoff | **PC tamamlandı** |
| 4 | Oturum yöneticisi: `IModeSession`, mevcut akışı saran `MonitorSession`, cihaz başına `DeviceSessionManager`, mod geçişi + rollback | **PC tamamlandı** |
| 5 | Deck bağlantı temeli: WPF içinde bağımsız `DeckApiHost` (motor kapalıyken de çalışır), WSS/TLS, eşleştirmede sertifika parmak izi pinleme, cihaz anahtarı (Windows DPAPI / Android Keystore), sürümlü mesaj zarfı, rate limit/boyut limiti/replay koruması, `profile.get`/`profile.update` (`baseRevision`) | **Tamamlandı** (24.12.2026 cihazda denendi) |
| 6 | Telemetri: tek merkezi collector (CPU/RAM/GPU/disk/ağ; sıcaklık yalnız sensör varsa, yoksa `unavailable`), delta + abonelik, sınırlı geçmiş; Android native widget grid | **Tamamlandı** (24.12.2026 cihazda denendi) |
| 7 | Kontrol: allowlist komut servisi, kısayol/uygulama/ses/medya, izin ekranları, PC panel düzenleyici | **Tamam** (aşağıda) |
| 8 | USB aksesuar bağlantısı (AOA) | **İptal** (24.12.2026: cihazda çalışmadı, kod kaldırıldı) |

## Faz 1 davranış değişiklikleri

- Liste yenileme motorda hiçbir şey değiştirmez (`DeviceInventory.ReadAsync`).
- İlk açılışta, motorda zaten monitör ayarlı cihazlara tek seferlik `Monitor` profili verilir (`Origin = LegacyMigration`); mevcut tabletler çalışmaya devam eder.
- Yeni cihaz yalnızca PC'de kullanıcının başlattığı eşleştirme penceresinde (PIN gir: 2 dk, QR göster: 10 dk, USB onayı: 5 dk) belirirse Monitör olarak kurulur.
- Pencere dışında beliren cihaz "Kullanım modu seçilmedi" durumunda listelenir; "Monitör olarak kur" düğmesi onay diyaloğuyla kurar.
- USB'de onaysız bağlantı yalnızca seri numarası bir profile bağlıysa ve cihaz motorda hâlâ eşleşmişse yapılır (`DeviceProfile.UsbSerial`). Eski `UsbPairedSerials` listesi artık güven kaynağı değil. Diğer cihazlar için "USB cihazını eşleştir" onayı olmadan APK kurulumu, tethering veya eşleştirme yapılmaz; bağ, onaydan sonra eşleşen (ya da zaten eşleşmişse yeni bağlanan) cihazla kurulur. Eşleşme kaldırılınca USB güveni de kalkar.
- USB ağı tek bağdaştırıcıyla çalıştığı için aynı anda tek USB cihazı kurulur; ikinci cihaz için açıklayıcı mesaj gösterilir.
- Android: QR/USB bağlantısıyla gelen OTP, uygulama o PC ile zaten eşleşmişse kullanılmaz (motorda çift kayıt önlenir).
- Ad değiştirme yalnızca adı değiştirir; izin, sanal ekran, görüntü modu ve do/undo korunur. `ConfigureAsMonitorAsync` artık kullanıcının do/undo komutlarını silmez.
- Eşleşmeyi kaldırmak motordaki sertifika kaydını ve cihaz profilini siler.
- Profil dosyası okunamazsa ezilmez; `devices.json.bad-<zaman>` olarak yedeklenir ve uyarı gösterilir.

## Faz 2-3 davranış değişiklikleri (PC)

- Sağ panel iki liste: **Keşfedilen cihazlar** (USB/adb'de görülen; eşleşmemiş, yetki bekleyen, eşleşmiş ama otomatik başlamayan) ve **Eşleşmiş cihazlar**. Keşif hiçbir kurulum/eşleştirme başlatmaz (`DiscoveryRegistry`). Eski tek "USB cihazını eşleştir" düğmesi kaldırıldı; her keşif satırında "Eşleştir" / "Bağlan" var.
- "Yenile" düğmesi: motor listesini ve USB taramasını hemen yapar, başarısızlık sayaçlarını sıfırlar.
- Cihaz "Ayarlar" paneli (`DeviceDetailWindow`): kullanım modu (Monitör / Deck yakında / Kullanılmıyor), USB'de takılınca otomatik başlat, koparsa yeniden bağlan, tercih edilen bağlantı (Otomatik/USB/Wi-Fi), USB bağını kaldır. Monitör seçimi izinler eksikse onayla motoru yapılandırır; başarısızsa profil değişmez.
- `DevicePolicyService.EvaluateUsb`: USB'de onaysız otomatik başlatma yalnız şu koşulların hepsiyle: seri profile bağlı + cihaz motorda eşleşmiş + mod Monitör + izinler tam + otomatik başlat açık + tercih Wi-Fi değil. Eksikse `KnownManual` (keşif listesinde "Bağlan") ya da bağlanamaz (mod seçilmemiş/izin eksik).
- Bağlantı koparsa yeniden kurulum yalnız "yeniden bağlan" açıksa; kapalıysa cihaz keşif listesine "bağlantı koptu · Bağlan" olarak döner.
- `ReconnectBackoff`: USB kurulum başarısızlığında 5 sn → 15 sn → 30 sn → 1 dk → 2 dk, 6 başarısızlıktan sonra kablo yeniden takılana ya da "Yenile"ye kadar durur.
- Profil şeması v2: v1 Monitör profillerine otomatik başlat + yeniden bağlan verilir (Faz 1 USB davranışı korunur). Açık "Monitör olarak kur" / eşleştirme de bunları açar.
- USB hata ayıklama ile otomatik kurulum ayrı bir seçenek (`AppSettings.UsbDebugSetup`), **varsayılan kapalı**. Açmak uyarı onayı ister. Kapalıyken adb hiç çalışmaz: PC yalnızca kullanıcının telefonda açtığı USB tethering ağını bulur ve önceliğini düşürür; bağlantıyı ve ilk eşleştirmeyi (PIN/QR) telefondaki uygulama başlatır. Keşif listesi bu modda USB cihazı göstermez. Eski sürümden gelen ve USB modunu kullanan kurulumlarda açık kalır (`AppSettings.FromJson`). Şarj göstergesi de varsayılan kapalı; telefona root ile yazan komut kaldırıldı, gösterge yalnız okur.
- Sınır: Wi-Fi bağlantısını tablet başlatır.

## Faz 4 davranış değişiklikleri (PC)

- `Devices/Sessions`: `IModeSession` (`ActivateAsync`/`DeactivateAsync`, idempotent), `MonitorSession` (izin eksikse yapılandır; bırakırken açık oturumu kes), `IdleSession` (eşleşme kalır, `perm = 0`, sanal ekran kapalı; ad/görüntü modu/do-undo korunur — `IEngineClient.RevokeAccessAsync`).
- `DeviceSessionManager.SwitchAsync(from, to)`: cihaz başına kilit (aynı cihaza eşzamanlı geçişler sıralanır, farklı cihazlar paralel). Sıra: eski modu bırak → yeni modu etkinleştir; hata olursa eski mod yeniden etkinleştirilir ve hata iletilir, profil değişmez. Kaynak "Kullanılmıyor" ise geri alma izinlere dokunmaz.
- Monitör → Kullanılmıyor: bağlıysa oturum kesilir, sonra izinler kapatılır; tablet artık akış alamaz ama yeniden eşleştirme gerekmez. Kullanılmıyor → Monitör: izinler yeniden kurulur.
- Kullanılmıyor → Kullanılmıyor (ör. hiç kurulmamış cihazın ayarlarını kaydetmek) motora hiç dokunmaz. Monitör → Monitör yalnız izin eksikse onarır.
- Deck hedefi motora hiç çağrı yapmadan reddedilir (Faz 5'te `DeckSession` eklenecek).
- Akışı tablet başlattığı için PC tarafı "oturum başlat" yapmaz; "etkin mod" = cihazın bağlanabileceği yapılandırma.
- Yerel derleme: PC'de yalnız .NET SDK 11 olduğu için `global.json` `rollForward: latestMajor` (hedef hâlâ net10.0, CI 10 SDK'sıyla derler).

## Faz 5 — Deck bağlantı temeli (adımlar)

| Adım | Kapsam | Durum |
|---|---|---|
| 5.0 | Deck için asgari Faz 2-3: kartta Monitör/Deck seçimi, `DeckSession`, `DeviceProfile.DeckProfileId` + `CanEditDeck` (şema v3) | **Tamamlandı** |
| 5.1 | `DeckProfile` modeli (sayfa, widget, ekran sınıfına göre `layout`) + `DeckProfileStore` (`deck-profiles.json`, varsayılan ortak profil, artan `revision`, atomik yazma, `baseRevision` çakışma kontrolü, doğrulama: widget tipi allowlist, sayı/boyut sınırları) | **Tamamlandı** |
| 5.2 | Protokol: sürümlü zarf (`version`, `messageId`, `type`, `timestampUtc`, `payload`), tipli payload DTO'ları, kodlayıcı (mesaj boyutu sınırı, bilinmeyen sürüm/tip → `error`), replay koruması (messageId penceresi + saat sapması sınırı) | **Tamamlandı** |
| 5.3 | Bağlantı başına token-bucket rate limit (saf sınıf, zaman sağlayıcıyla test) | **Tamamlandı** |
| 5.4 | `DeckApiHost`: `TcpListener` + `SslStream` + `WebSocket.CreateFromStream` (ek bağımlılık yok, motordan bağımsız, yalnız LAN). Karşılıklı TLS: sunucu sertifikası motorun `credentials/cacert.pem` (Android bunu Moonlight eşleştirmesinde zaten pinledi); istemci sertifikası Android'in eşleştirme sertifikası, `sunshine_state.json` içindeki kayıtla parmak izinden `DeviceId`'ye eşlenir. Bağlantı yalnız profil modu Deck ise kabul edilir; eşleşme iptali sertifikayı sildiği için eski kimlik reddedilir. Cihaz kimliği mesajdan değil sertifikadan alınır | **Tamamlandı** |
| 5.5 | Oturum: `session.hello`/`session.ready`/`session.close`, `ping`/`pong`, boşta zaman aşımı; `profile.list`/`profile.get`/`profile.update` (`CanEditDeck` zorunlu, çakışmada `error: conflict`), `profile.changed` yayını; mod Deck'ten çıkınca `DeckSession.DeactivateAsync` cihazın Deck bağlantılarını kapatır | **Tamamlandı** (kapatma kancası 5.6'da bağlanacak) |
| 5.6 | WPF entegrasyonu: host uygulamayla açılır (motor kapalıyken de), port ayarı, durum göstergesi, güvenlik duvarı kuralı (yalnız özel ağ) | **Tamamlandı** |
| 5.7 | Android istemci: WSS istemcisi (mevcut kimlik + pinli sunucu sertifikası), son profil önbelleği salt okunur; APK CI'da `workflow_dispatch` ile doğrulanır | **Kod tamam** (CI + cihaz denemesi bekliyor) |

### 5.0 davranış değişiklikleri (PC)

- Eşleşmiş cihaz kartında **Monitör / Deck** seçimi; etkin mod vurgulu. Geçiş onay ister, `DeviceInventory.ChangeModeAsync` yalnız modu değiştirir, diğer tercihler korunur. Başka moddan Monitör'e geçiş açık "Monitör olarak kur" ile aynı varsayılanları verir.
- `DeckSession`: Deck yayın motorunu kullanmaz; motor tarafında en düşük yetki (eşleşme kalır, akış izinleri ve sanal ekran kapatılır; ad, görüntü modu, do/undo korunur). Monitör → Deck: açık oturum kesilir, izinler kaldırılır. Deck → Monitör başarısızsa geri alma motora dokunmaz.
- Deck'te "USB'de takılınca otomatik başlat" her zaman kapalı (otomatik yayın yalnız Monitör'de).
- Ayarlar panelinde DECK bölümü: profil (şimdilik "Varsayılan (ortak)"; profil deposu 5.1'de) ve "Bu cihaz Deck yerleşimini düzenleyebilir" (`CanEditDeck`, varsayılan kapalı, yalnız Deck seçiliyken).
- Profil şeması v3: `DeckProfileId` (null = varsayılan ortak profil), `CanEditDeck` (false). v2 dosyalar davranış değişmeden yükseltilir.
- Sınır: mod değiştirmek motor açıkken yapılır (izinleri geri almak motoru gerektirir). Motor kapalıyken Deck'e geçiş 5.6'da ele alınacak.

### 5.1 Deck profil deposu

- `Deck/DeckProfileModels.cs`: `DeckProfile` (`Id`, `Revision`, `UpdatedUtc`, `Content`), `DeckProfileContent` (ad + sayfalar; `profile.update` bunu taşır), `DeckPage` (widget'lar + `DeckLayouts`), `DeckLayouts` (`phonePortrait` 4 sütun, `phoneLandscape`/`tablet` 8 sütun, en çok 32 satır), `DeckPlacement`, `DeckWidgetTypes` (cpu, gpu, ram, temperature, disk, network; komut widget'ı Faz 7'de allowlist servisiyle).
- `DeckProfileValidator`: en çok 16 sayfa, sayfa başına 48 widget, 64 karakter başlık, kimlik `[A-Za-z0-9_-]{1,40}` ve profil içinde tekil, tip allowlist'i, yerleşimde ızgara dışı/tekrar/çakışma/sayfada olmayan widget reddi.
- `Deck/DeckProfileStore.cs`: varsayılan ortak profil (`default`, silinemez), `Update(id, baseRevision, content)` → `Ok` / `Conflict` (güncel profil döner) / `Invalid` / `NotFound`; `Create`, `Delete`, `Resolve` (atanmış profil yoksa varsayılan), `Changed`/`Deleted` olayları (5.5'te `profile.changed`), en çok 32 profil. Disk yazılamazsa bellek geri alınır. Geçersiz kayıtlar yüklenmez, bozuk dosya yedeklenir.
- Henüz uygulamaya bağlı değil (5.6); Ayarlar panelindeki profil adı 5.6'da bu depodan gelecek.

### 5.2 Protokol

- `Deck/Protocol/DeckMessages.cs`: zarf (`version`, `messageId`, `type`, `timestampUtc`, `replyTo`, `payload`), mesaj tipleri, hata kodları ve tipli payload kayıtları. İstek → yanıt: `session.hello` → `session.ready`, `profile.list` → `profile.list.result`, `profile.get`/`profile.update` → `profile.snapshot`, hata → `error` (`replyTo` ile). Sunucu itmesi: `profile.changed`. Çakışmada `error{code:"conflict", current}`, doğrulamada `error{code:"invalid", details}`.
- Cihaz kimliği zarfta yok; oturum kimliği TLS istemci sertifikasından gelir.
- `DeckCodec`: sıra boyut (1 MiB) → JSON (derinlik 16) → zarf alanları → sürüm (1) → tip (yalnız istemciye açık tipler). Payload katı: bilinmeyen alan, eksik zorunlu alan, null ve sayısal enum reddedilir. En büyük geçerli profil (16×48 widget, üç yerleşim, kaçışlı Türkçe başlıklar) sınırın altında kalır (test).
- `ReplayGuard`: bağlantı başına son 4096 messageId tekrarı ve `session.hello`'da ölçülen saat sapmasına göre ±2 dk kayma reddi (cihaz saati yanlış olsa da çalışır). TLS zaten oturumlar arası tekrarı engeller.

### 5.3 Rate limit

- `DeckRateLimiter`: bağlantı başına token bucket (20 jeton patlama, saniyede 10). Maliyet: `profile.update` 5, `profile.list`/`profile.get` 2, diğerleri 1. Aşımda `rate_limited`; art arda 20 red bağlantının kapatılmasını ister, başarılı istek sayacı sıfırlar.

### 5.4 Kimlik ve yetki (ilk kısım)

- Motor kodundan doğrulandı: `sunshine_state.json` → `root.named_devices[]` her kayıtta `uuid` + PEM `cert` (host/src/nvhttp.cpp). Android istemcisi eşleştirmede PC sertifikasını pinler (`NvHTTP` trust manager, `ComputerDetails.serverCert`) ve kendi istemci sertifikası + anahtarıyla bağlanır (`AndroidCryptoProvider`).
- `Deck/Host/DeckIdentity.cs`: `PairedClientCertificates` (SHA-256 DER parmak izi → uuid; dosya yoksa boş = kimse bağlanamaz, bozuk kayıt atlanır), `DeckDeviceAuthorizer` (sertifika eşleşmiş bir cihaza ait **ve** profil modu Deck olmalı; her bağlantıda güncel kayıt okunur, eşleşme iptali anında geçerli), `DeckPrincipal` (kimlik, ad, `CanEditDeck`, profil — hepsi PC kaydından), `DeckServerCertificate` (motorun `credentials/cacert.pem` + `cakey.pem`; SChannel için PKCS#12 ile yeniden yüklenir).
- Mimari belgeden sapma (bilinçli): yeni anahtar üretilmediği için DPAPI/Android Keystore gerekmedi; PC'de motorun mevcut anahtarı, Android'de uygulamanın mevcut eşleştirme kimliği kullanılır. Ayrı eşleştirme adımı yok, güven kökü tek.

### 5.4–5.5 Sunucu ve oturum

- `Deck/Host/DeckApiHost.cs`: `TcpListener` (varsayılan port 48020, motor portlarıyla çakışmaz; IPv6 dual-mode) → yalnız yerel ağ adresi (loopback, 10/8, 172.16/12, 192.168/16, 169.254/16, fe80::/10, fc00::/7; CGNAT/Tailscale 100.64/10 ve genel adresler reddedilir) → en çok 16 bağlantı → TLS 1.2/1.3, istemci sertifikası zorunlu, 10 sn el sıkışma süresi → `DeckDeviceAuthorizer` (yetkisizse WebSocket'e yükseltmeden `403`) → `GET /deck/v1` upgrade doğrulaması (8 KB başlık sınırı, erken çerçeve reddi) → `101` → `WebSocket.CreateFromStream`. `CloseDeviceAsync(deviceId)` cihazın oturumlarını kapatır. Profil `Changed`/`Deleted` olayları ilgili bağlantılara `profile.changed` olarak itilir.
- `Deck/Host/DeckConnection.cs`: ilk mesaj `session.hello` olmalı (değilse `forbidden` + kapatma). Her mesaj: kod çözme → replay → hız sınırı → işleme. Yalnız metin çerçeve, birleşik mesaj 1 MiB sınırı, 90 sn mesajsızlıkta kapatma (istemci 30 sn'de bir `ping`), art arda 10 hatada kapatma. `profile.update`'te yetki ve mod PC kaydından yeniden okunur (oturum sırasında izin kaldırılırsa hemen geçerli), yalnız cihaza atanmış profil düzenlenebilir. Gönderimler tek kilitle sıralanır.
- Entegrasyon testi gerçek TLS + WebSocket ile loopback üzerinde: Deck cihazı oturum açar, ping/pong, `profile.get`, `profile.update` (+ `profile.changed`), eski revizyonla `conflict` + güncel profil; düzenleme izni olmayan cihaza `forbidden` ama PC'deki değişiklik itilir; Monitör modundaki ve eşleşmemiş sertifika WebSocket'e ulaşamaz; hello'dan önce mesaj oturumu kapatır; `CloseDeviceAsync` oturumu bitirir.

### 5.6 WPF entegrasyonu

- `Deck/DeckService.cs`: sunucu yalnız Deck modunda en az bir cihaz varken açılır, son Deck cihazı çıkınca kapanır (gereksiz açık port yok). Uygulama açılışında motordan önce senkronize edilir; motor kapalıyken de çalışır. Motorun sertifikası yoksa (hiç paylaşım başlatılmamış) durum "paylaşımı bir kez başlatın" olur; motor ilk açıldığında yeniden denenir.
- Güvenlik duvarı: `MyG MobileMonitor Deck` kuralı yalnız bu program + TCP 48020 + **özel/etki alanı** ağ profili. Windows ağı "Ortak" olarak işaretliyse Deck bağlanamaz (bilinçli; ağı Özel yapın). Kaldırmada kural silinir (`Cleanup`).
- Kayıt: `%ProgramData%\...\deck.log` (1 MB'ta döner); bağlantı/ret nedeni/profil güncellemesi; sertifika, anahtar ve mesaj içeriği yazılmaz.
- `Controller`: mod/ayar değişikliğinde ve eşleşme kaldırmada cihazın açık Deck oturumu kapatılır (istemci güncel yetkiyle yeniden bağlanır), ardından sunucu senkronize edilir. Deck cihazının durumu sunucudan gelir: bağlıysa "Deck olarak bağlı" (yeşil, `ActiveDeck`), sunucu kapalıysa neden durum satırına eklenir.
- Ayarlar paneli: Deck profili açılır listesi (gerçek depodan; silinmiş profil varsayılana düşer), yalnız Deck seçiliyken etkin.
- Sınır: eşleşmiş cihaz listesi hâlâ motor API'sinden gelir; motor kapalıyken Deck sunucusu çalışır ama listede cihaz görünmez. Mod değiştirmek motor açıkken yapılır.

### 5.7 Android istemci

- `com.limelight.deck.DeckClient`: OkHttp WebSocket (`wss://<PC adresi>:48020/deck/v1`). Güven yalnız eşleştirmede pinlenen PC sertifikası (`ComputerDetails.serverCert`; CA zinciri veya ad doğrulaması yok, IP ile bağlanılır), kimlik uygulamanın eşleştirme istemci sertifikası (`AndroidCryptoProvider`, karşılıklı TLS). Akış: `session.hello` (ekran sınıfı: en kısa kenar ≥ 600dp tablet, değilse yönlendirmeye göre telefon dikey/yatay) → `session.ready` → `profile.get`; 30 sn'de bir `ping`; `profile.changed` ile canlı güncelleme. Koparsa 2/5/10/30 sn aralıkla yeniden dener; 403'te "PC'de cihazı Deck moduna alın" der.
- `com.limelight.deck.DeckActivity`: PC seçildikten sonraki ekranda "Deck paneli" bağlantısıyla açılır (motor/yayın gerekmez). Son alınan profil `files/deck/<pc-uuid>.json` olarak atomik yazılır; bağlantı yokken "çevrimdışı, salt okunur" gösterilir. Widget'lar sayfa sayfa kart olarak listelenir; değer alanı telemetri (Faz 6) gelene kadar "veri yok" (sahte değer yok). Düzenleme (sürükle-bırak) Faz 7.

## Faz 6 — Telemetri (PC)

- `Deck/Telemetry/TelemetryCollector.cs`: tek merkezi toplayıcı. Her kaynak tik başına (1 sn) bir kez örneklenir, sonuç tüm bağlantılara dağıtılır; widget veya bağlantı başına sorgu yoktur. Yalnız en az bir abone varken çalışır (referans sayımı); son abone gidince durur, geçmişi ve kaynakların fark durumunu sıfırlar. Geçmiş ölçüm başına 60 örnekle sınırlı. Kaynak hata verirse ölçümleri `unavailable` olur, diğerleri sürer.
- Durumlar: `ok`, `pending` (fark tabanlı sayacın ilk örneği), `unavailable` (bu PC'de kaynak yok/okunamadı). İstemci `unavailable`'da değer göstermez.
- Ölçümler: `cpu.usage` %, `ram.usage` %, `ram.used`/`ram.total` B, `gpu.usage` %, `gpu.memoryUsed` B, `disk.activity` %, `disk.read`/`disk.write` B/s, `net.down`/`net.up` B/s, `cpu.temperature`/`gpu.temperature` °C. Widget tipi → ölçüm eşlemesi `TelemetryMetrics.ForWidget`.
- `Deck/Telemetry/WindowsTelemetrySources.cs` (ek paket yok): CPU `GetSystemTimes` farkı; RAM `GlobalMemoryStatusEx`; ağ: çalışan, loopback/tünel olmayan bağdaştırıcı bayt sayaçlarının farkı; disk ve GPU: PDH İngilizce sayaç yolları (`PhysicalDisk(_Total)` boşta süre → etkinlik, okuma/yazma B/s; `GPU Engine(*engtype_3D)` kullanım toplamı, `GPU Adapter Memory(*)` ayrılmış bellek toplamı; Windows 10 1709+/WDDM 2, yoksa `unavailable`). **Sıcaklık: unavailable.** Windows'ta sürücü yüklemeden güvenilir CPU/GPU sıcaklığı okuyan API yok (WMI termal bölge çoğu PC'de yanlış/boş; LibreHardwareMonitor çekirdek sürücüsü ister). Sonradan isteğe bağlı sağlayıcı olarak değerlendirilecek.
- Protokol: `telemetry.subscribe {metrics:[...]}` (tam liste, öncekinin yerine geçer; boş = abonelik biter; en çok 32; bilinmeyen kimlik `bad_request`) → `telemetry.snapshot {intervalMs, metrics:[{id, unit, status, value, history}]}`; sonra yalnız değişen değerler `telemetry.delta {values:[{id, status, value}]}`. Değerler kaynakta yuvarlanır (% 0,1; bayt tamsayı) ki gereksiz delta gitmesin.
- Testler: tik başına tek örnek, sınırlı geçmiş, hatalı kaynak, referans sayımı ve sıfırlama, widget eşlemesi, **gerçek Windows kaynakları** (değer aralığı, sıcaklığın unavailable olması), TLS üzerinden abonelik → snapshot → delta → değişmeyende delta yok → abonelik bitince toplama durur.

## Faz 6 — Android widget ızgarası

- `DeckGridLayout`: sütun sayısı ekran sınıfına göre (telefon dikey 4, yatay/tablet 8), satır yüksekliği hücre genişliğinden. Profildeki o ekran sınıfının yerleşimi uygulanır; yerleşimde olmayan widget'lar altına sırayla dizilir (dikeyde 2, geniş ekranda 4 yan yana). Döndürmede yeniden yerleşir.
- `DeckWidgetView`: native Canvas kartı: başlık, ana değer, alt satır (RAM kullanılan/toplam, GPU bellek, disk okuma/yazma, ağ yükleme, GPU sıcaklığı) ve ana ölçümün 60 örneklik çizgi grafiği (yüzdeler 0-100, diğerleri en büyük değere göre; veri olmayan aralık boş kalır).
- `DeckTelemetry`: snapshot + delta durumu. `ok` dışında değer gösterilmez: `pending` "…", `unavailable` ve bağlantı yokken "veri yok".
- Abonelik: profil her alındığında (bağlanınca ve `profile.changed`'de) profildeki widget'ların ölçümlerine abone olunur; ekran kapanınca (onStop) bağlantı kapanır ve PC toplamayı durdurur.

## Faz 7 — Kontrol ve panel düzenleyici

- Widget'lar: eylem düğmesi, çalan medya, ses düzeyi, mikrofon, parlaklık, saat, geri sayım, kronometre, boş alan, pil, açık kalma süresi, en çok CPU kullanan program (Faz 6'dakilere ek).
- `Deck/DeckCatalog.cs`: hazır eylemler (allowlist). Android'deki `DeckCatalog.java` yalnız görünümü taşır; kimlikler aynı olmalı.
- `Deck/DeckShortcutStore.cs` (`deck-shortcuts.json`): PC'de tanımlanan uygulama, klasör, web adresi ve tuş kısayolları. Hedef istemciye gönderilmez.
- Protokol: `widget.command {widgetId, command, value?, confirmed?}` → `widget.command.result` ya da `error`. İstemci eylem kimliği göndermez; PC, profildeki widget'tan okur (`DeckCommand.Resolve`). Kapatma, uyku, yeniden başlatma onaysız `confirm_required` döner. `shortcut.list` → ad, tür, simge.
- İzin: `DeviceProfile.CanControlPc`, her komutta kayıttan yeniden okunur. Kartta Deck'e geçerken onayla açılır, daha önce Deck olan cihazlarda kapalıdır; cihaz ayarlarından değişir.
- Programlar Gezgin üzerinden açılır: uygulama yönetici çalıştığı için doğrudan başlatılan program da yönetici olurdu.
- `DeckEditorWindow`: sayfalar, sürükleyerek sıralama, galeri, kısayol oluşturma. Kaydet, bağlı tabletlere hemen gider ve sabit yerleşimleri temizler (sıra esas alınır).
- Hiç düzenlenmemiş boş varsayılan profil `DeckTemplates.Default` ile değiştirilir.

### 7.1 Mod eşitleme (PC ↔ tablet)

- Mod PC'deki cihaz profilinde tutulur. Tablet bağlantı ekranı açıkken `wss://<PC>:48020/mode/v1` oturumunu açık tutar; Monitör modundaki cihaz da bağlanır, bu yüzden Deck sunucusu kullanılan herhangi bir cihaz varken açıktır.
- `mode.set {mode}` (tablet → PC, yalnız monitor/deck), `mode.changing` ve `mode.state` (PC → tablet). `mode.changing` gelince tablet yayını hata göstermeden kapatır; başarısız geçişte `mode.state` eski modu bildirir ve yayın geri açılır.
- PC'den değişince tablet yeni modu kendiliğinden açar. Tablette kart seçilince PC değişir, ekranı kullanıcı açar; yayın menüsündeki ve Deck'teki geçiş düğmeleri doğrudan açar.
- Bu oturumdan profil, telemetri ve komut kullanılamaz. Kullanıcının kapattığı `CanControlPc` izni mod değişimiyle geri açılmaz.

#### Şarj gücü (`/mode/v1`)

- `charge.subscribe {"enabled": bool, "background": true}` (PC → cihaz): "Telefon şarj gücünü göster" açıksa `mode.state` yanıtından sonra `true`; ayar değişince bağlı cihazlara yeniden gider. Ayar kapalıyken bağlanan cihaza gönderilmez (varsayılan: abonelik yok). Abonelik oturumla biter.
- `charge.report` (cihaz → PC, 2 sn'de bir): `{"ma": int, "mv": int, "level": int, "plugged": bool, "status": "charging|discharging|full|not_charging", "model": string}`. Tüm alanlar zorunlu, fazladan alan kabul edilmez. `ma`: + bataryaya giriyor, - çıkıyor, |ma| ≤ 15000; `mv`: batarya voltajı, 2500-5000; `level` 0-100; `model`: `Build.MODEL`, 1-64 karakter. Yanıt yoktur; geçersiz ya da abonelik kapalıyken gelen rapor sessizce atlanır. Cihaz kimliği sertifikadan alınır.
- **Sürüm uyumu:** abonelik yetenek bildirimidir, ayrı sürüm alanı yoktur. Eski uygulama bilinmeyen tipi yok sayar (`DeckClient.handle`, `default`). Eski PC bilinmeyen tipe `unknown_type` hatası döner, bağlantıyı kesmez; ama uygulama her `error`'u süren mod isteğinin reddi sayar (`ModeLink.onError`). Bu yüzden **cihaz `enabled: true` almadan rapor göndermez.**
- Hız sınırı değişmedi: rapor 1 jeton harcar (0,5/sn), sınır 10/sn.
- Gösterge (`ChargeBoard`): rapor ve adb aynı listede. Model aynı ve pil yüzdesi farkı en çok 5 ise tek satır (ölçüm rapordan, port türü adb'den); fark büyükse iki ayrı cihaz sayılır. 8 sn rapor gelmezse (arka plan oturumu açıkken 40 sn) ya da cihazın rapor verebilen son oturumu kapanırsa satır kalkar. Değerler diske yazılmaz.

#### Arka plan şarj oturumu (`/charge/v1`)

- Uygulama arka plandayken şarj raporu içindir. Port, karşılıklı TLS, `session.hello`, tekrar koruması, hız sınırı ve 90 sn boşta kalma süresi `/mode/v1` ile aynı (rapor gitmiyorsa 30 sn'de bir `ping`).
- **Yetenek:** `/mode/v1` üzerindeki `charge.subscribe` içinde `"background": true` (`enabled` false olsa da bulunur). Uygulama `/charge/v1`'i yalnız bunu gördüyse dener: eski PC bilinmeyen yolu Deck yetkisiyle değerlendirir. Eski uygulama yalnız `enabled` alanını okur, fazla alanı yok sayar (`DeckClient.handle`).
- **Akış:** `session.hello` → yanıt her zaman `charge.subscribe` (`replyTo` ile; ayar kapalıysa `enabled: false`). Ayar değişince yeniden gider. `enabled: true` iken cihaz `charge.report` gönderir; biçim yukarıdakiyle aynı. Oturum mesajları (`ping`, `pong`, `session.close`) dışındaki her tip `unknown_type` alır.
- **Aralık:** 5 sn; ekran kapalı ve fişteyken 15 sn. PC'de zaman aşımı, bu oturum açık olduğu sürece 40 sn (`ChargeBoard.BackgroundReportTimeout`); mod oturumundan devralırken satır titremez.
- **Yetki:** motorun eşleşme kaydı + PC'deki cihaz profili; mod aranmaz, "Kullanılmıyor" cihaz da bağlanabilir. Eşleşme yoksa 403. Eşleşme kaldırılınca oturum hemen kapanır, "Kullanılmıyor" seçilince açık kalır.
- Cihaz başına bir oturum; yenisi eskisinin yerine geçer. Bağlantı sınırı panel ve mod oturumlarından ayrı sayılır, dolunca 503. Cihaz "kullanılıyor" sayılmaz: `HasClients`, cihaz kartı, sessiz güncelleme ve yayın etkilenmez.
- **Dinleme:** şarj göstergesi açık ve eşleşmiş cihaz varsa Deck sunucusu paylaşım kapalıyken de açıktır. Ayar kapanınca önce `enabled: false` gider, sonra kullanılan cihaz yoksa sunucu durur.
- **Uygulama tarafı** (`ChargeLinkService`, kararlar `ChargePolicy`): `background` ve `enabled` gelince PC (kimlik, adresler, sabitlenen sertifika) saklanır ve ön plan servisi uygulama görünürken başlar; cihaz açılınca ve uygulama güncellenince geri açılır. Mod oturumu rapor verirken servis susar, oturumu açık kalır. Ekran kapalı ve fişsizken oturum kapanır. Yeniden deneme 5, 15, 60 sn, sonra 5 dk; bilinen adresler olmazsa mDNS ile bulunanlar denenir, mobil veriden denenmez. `enabled: false` servisi durdurur, uygulama açılınca yeniden sorulur; 403 saklanan PC'yi siler.

### 7.2 Günlük kullanım

- **Pano:** `clipboard` widget'ı, `clipboard.subscribe {active}` → `clipboard.items`. Yalnız `CanControlPc` olan cihaz görür. Son 12 metin PC'de yalnız bellekte tutulur, diske ve günlüğe yazılmaz; parola yöneticilerinin işaretlediği içerik alınmaz. Panellerde bu widget yoksa pano izlenmez. `widget.command paste` değeri kayıt kimliğidir.
- **Hazır panel sürümü:** Kayıtlı profil `DeckTemplates.V1` ile birebir aynıysa `Default` ile değişir; düzenlenmiş profil korunur.
- **Android:** son PC'ye otomatik bağlanma (uygulama açılışında bir kez), sayfaları kaydırarak geçiş, dokunulmayınca karartma (ilk dokunuş yalnız uyandırır).
- **Sessiz güncelleme:** pencere kapalı, PC'ye 5 dk dokunulmamış, yayın ve açık tablet yokken kurulur; 03-06 arası yalnız Deck bağlıyken de kurulur. Paylaşım açıksa `--share` ile geri açılır.

### 7.3 Programa göre sayfa, zincir, telefonda düzenleme, uygulama sesleri

- **Programa göre sayfa:** `DeckPage.Apps` süreç adları. `ForegroundApp` 0,5 sn'de bir öndeki sürecin yalnız adını okur; `page.focus {pageId|null}` gider. Tablet ayarı Kapalı / Öner (varsayılan) / Otomatik: Öner'de sayfa kendiliğinden değişmez, sekmelerin yanında "program ›" düğmesi çıkar; Otomatik'te program 8 sn önde kalınca ve 15 sn dokunulmadıysa geçilir (`DeckPageFollow`). Kapalı'da program sayfaları hep sekmededir; diğerlerinde yalnız açıkken (Otomatik'te ilgili program öndeyken de). Hazır sayfalarda PLC'ye yükleme ve çalıştır/durdur bilerek yoktur. ISPSoft kısayolları ISPSoft kullanım kılavuzundan alınmıştır.
- **Çoklu işlem:** `DeckShortcutKind.Macro`, `Steps`: eylem, `shortcut:<kimlik>`, `wait:<ms>`. En çok 20 adım; onay isteyen eylem ve iç içe zincir yasak.
- **Hazır metin:** `DeckShortcutKind.Text`, Unicode tuş olarak yazılır, pano değişmez.
- **Tuş dizisi:** `Ctrl+K Ctrl+C` (boşlukla, en çok 4).
- **Uygulama sesleri:** `mixer` widget'ı, `audio.apps` metin ölçümü (JSON: `id, name, volume, muted, level, active, solo`), `set:<uygulama>` / `mute:<uygulama>` / `solo:<uygulama>` komutları. Bütün etkin çıkışların oturumları okunur, program tek satırdır. Oturumu kapanan satır 30 sn durur. Ses çıkaranlar üstte; tablette parmak listedeyken sıra değişmez.
- **Yalnız bunu duy** (`solo`, satırı basılı tut): diğer oturumlar susturulur, önceki durumları önce `mixer-restore.json`'a yazılır. İkinci basış, isteyen bağlantının kapanması, Deck'in ya da programın kapanması geri verir; çökmede sonraki açılış, o sırada kapalı olan programda yeniden açılışı düzeltir. Kullanıcının bu arada elle değiştirdiği uygulamaya dokunulmaz.
- **Ses çıkışı:** `outputs` widget'ı, `audio.outputs` metin ölçümü (JSON: `id, name, kind, selected, hidden`), `select:<aygıt kimliği>` komutu. Yalnız o an listelenen kimlik kabul edilir; bütün roller birlikte geçer. PC'deki düzenleyicide gizlenen çıkışlar `deck-outputs.json`'dadır, kullanımdayken yine görünür. "Tablet" satırı 7.4'te.
- **Eski APK:** bilinmeyen widget türü `DeckWidgetView`'a düşer: adı yazan boş karo, ölçüm istemez.
- **Telefonda düzenleme:** `CanEditDeck` ister; içerik kopyası üzerinde taşı/sil/ekle, `profile.update` ile kaydedilir, çakışmada PC'deki hal yeniden alınır.

### 7.4 Deck'te PC sesi tablette (`/audio/v1`)

- **Yetenek:** `session.ready` içinde `tabletAudio: true`. Uygulama `audio.tablet` ölçümünü ve `/audio/v1` yolunu yalnız bunu gördüyse kullanır: eski PC bilinmeyen ölçümde aboneliğin tümünü reddeder.
- **Seçim:** `outputs` widget'ında `widget.command` `tablet`; geri dönüş herhangi bir `select:<aygıt kimliği>`. `audio.tablet` metin ölçümü (JSON: `name, selected, device, deviceName`); tablet dinlerken `audio.outputs` içinde seçili satır yoktur. PC susturulamıyorsa ad "Tablet + PC"dir. Yayın sürerken ölçüm `unavailable`, satır görünmez.
- **Oturum:** aynı port ve karşılıklı TLS; Deck yetkisi + `CanControlPc`, yoksa 403. PC → tablet ikili mesaj: 1920 bayt = 10 ms, 48 kHz stereo 16 bit PCM. Boş ikili mesaj: ses durdu; sessizlikte paket gitmez. Tablet veri göndermez.
- **Kapanış:** tablet 1000 ile kapatırsa ses hemen PC'ye döner; kopmada 30 sn beklenir, seçim 10 dakika hatırlanır (mimari 7.2). PC 1008 ile kapatırsa ses artık o tabletin değildir, yeniden bağlanılmaz. Oturum bağlantı sınırına sayılır, `HasClients`'ı etkilemez.
- **PC:** `AudioSwitchService` (T98 ile aynı durum makinesi, `IDeckAudio`), `WindowsLoopback` yakalama, `AudioConnection` gönderim.
- **Android:** `PcAudioService` (`mediaPlayback` ön plan servisi, "PC'ye ver" düğmesi, ses odağı, yeniden bağlanma), `PcAudioPlayer` (`AudioTrack`), `PcmBuffer` (30-100 ms hedefli titreşim tamponu; fazlası atılır), `PcAddresses` (yayınla ortak adres kaydı). Aramada susar; tablette başka oynatıcı başlarsa ses PC'ye verilir.
- Toplam gecikme (hedef 150 ms altı), kopma sonrası 3 sn hedefi ve gerçek ses: donanimda dogrulanmadi.

## Faz 8 — USB aksesuar (AOA): iptal

24.12.2026 cihaz denemesinde aksesuar modu çalışmadı; UsbDk sürücüsü, deneme aracı ve ayarı kaldırıldı. Kablo için USB ağı (tethering) ya da isteğe bağlı USB hata ayıklama yolu kullanılır.

## Test

`desktop/MyG.MobileMonitor.Tests` (xUnit v3, Microsoft.Testing.Platform). Yerelde: derle, sonra `desktop\MyG.MobileMonitor.Tests\bin\Debug\net10.0-windows10.0.17763.0\MyG.MobileMonitor.Tests.exe`. CI'da Build adımından sonra çalışır.

Manuel regresyon (cihazla): paylaşım başlat/durdur, PIN ile eşleştir → otomatik monitör, QR ile ekle → otomatik monitör, USB'de yeni cihaz → onay düğmesi, eski tablet → bağlanmaya devam, ad değiştir → bağlantı ve dokunma çalışıyor, kaldır → profil siliniyor, tepsi/güncelleme.
