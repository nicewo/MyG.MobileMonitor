model: opus
max_turns: 80
# T102 Deck modunda PC sesini tablette çal

T98 ve T101 bitmiş olmalı; yoksa BLOCKED yaz.

Deck modunda görüntü yayını yok, bu yüzden PC sesi tablete gitmiyor. Kullanıcı "Ses çıkışı" listesinden "Tablet"e dokununca PC sussun, ses tabletten gelsin; başka cihaza dokununca geri dönsün. Motor (host/) ve görüntü yayını BAŞLATILMAZ.

## Yapılacak
- PC uygulamasında WASAPI loopback yakalama; aynı port ve karşılıklı sertifikalı TLS üzerinde yeni yol `/audio/v1` (yalnız ses, tek yön; yetki Deck ile aynı kayıt ve `CanControlPc`). Biçim: 48 kHz stereo 16 bit PCM, 10 ms parçalar (yaklaşık 1,5 Mbit/s; yerel ağ ve USB için uygun, codec gerekmez). Yalnız "Tablet" seçiliyken açık; sessizlikte paket gönderme.
- PC'yi susturma, sanal ses aygıtı, kullanıcı ayarını koruma, kopma ve çökmede sesi geri açma: T98'deki AYNI durum makinesini kullan, ikinci bir kopya yazma. T98 bu PC'de "loopback da susuyor" bulduysa: Tablet satırı "İkisi" olarak çalışsın ve öyle yazsın; sahte "yalnız tablet" gösterme.
- Tablet: `AudioTrack` düşük gecikme, hedef toplam gecikme 150 ms altı, titreşim tamponu kendini ayarlasın; birikirse atla, gecikme büyümesin. Ses odağı (`AudioFocus`): arama gelince sus, bitince sür.
- Deck ekranı kapanırsa ya da uygulama arka plana giderse ses sürsün: `mediaPlayback` türünde ön plan servisi, "PC sesi çalınıyor" bildirimi ve "PC'ye ver" düğmesi. Servis uygulama öndeyken başlatılır.
- Aynı anda tek tablet; ikincisi seçerse ilki bırakır. Yayın moduna geçince T98 yolu devralır, ses iki kez çalmaz.
- Bağlantı koparsa 3 sn içinde kendiliğinden bağlan; T98 süresi dolarsa ses PC'ye döner ve listede bu görünür. T100'ün kablo/Wi-Fi geçişiyle uyumlu olmalı.
- Bu oturum `HasClients` ve mod mantığını bozmamalı; mevcut bağlantı sınırlarına uyar.

Testler: yetki, durum geçişleri, tampon mantığı (saf sınıf), kopma ve geri dönüş.
Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır). Gecikme ve gerçek ses: "donanimda dogrulanmadi" yaz.


## Result (2026-12-28 07:41, opus)
Local build: build.ps1 ok

Files changed:
- **desktop/MyG.MobileMonitor, yeni:** `Audio/DeckAudio.cs`, `Audio/WindowsLoopback.cs`, `Deck/Host/AudioConnection.cs`
- **desktop/MyG.MobileMonitor, değişen:** `Audio/{AudioHold,AudioSwitchService,SpeakerSilencer,WindowsAudioDevices}.cs`, `Controller.cs`, `Deck/DeckService.cs`, `Deck/Commands/{DeckCommandExecutor,DeckOutputs}.cs`, `Deck/Host/{DeckApiHost,DeckConnection}.cs`, `Deck/Protocol/DeckMessages.cs`, `Deck/Telemetry/{DesktopSources,TelemetryCollector}.cs`
- **desktop/MyG.MobileMonitor.Tests, yeni:** `DeckTabletAudioTests.cs`
- **android, yeni:** `deck/{PcAudioService,PcAudioPlayer,PcmBuffer,PcAddresses}.java`, test `deck/PcAudioTest.java`
- **android, değişen:** `GameLink.java`, `deck/{DeckActivity,DeckCatalog,DeckClient,DeckOutputList,DeckOutputsView,DeckTelemetry,ModeLink}.java`, `AndroidManifest.xml`, `strings.xml`, test `deck/DeckAudioListsTest.java`
- **docs:** `MYG-MOBILEMONITOR-ARCHITECTURE.md` (7.2), `MYG-MOBILEMONITOR-BACKEND-PLAN.md` (7.3, 7.4)
Build/Test:
- `dotnet run --project …/MyG.MobileMonitor.Tests`: 329 test, 0 hata
- `gradlew compileNonRoot_gameDebugJavaWithJavac`: not run (izin verilmedi)
- `build.ps1`: not run (izin verilmedi)
Remaining:
- Yeni Android testleri (`PcAudioTest`, `DeckAudioListsTest`) hiç çalıştırılmadı. `build.ps1` Android testlerini çalıştırmaz, ayrıca çalıştırılmalı.
- Gerçek ses, 150 ms altı gecikme, kopunca 3 sn içinde yeniden bağlanma, kablo/Wi-Fi geçişi, aramada susma ve arka planda çalma: donanimda dogrulanmadi.
- Tablette başka bir oynatıcı kalıcı olarak ses odağını alırsa ses PC'ye geri verilir. Görevde yazmıyordu, benim kararım.
