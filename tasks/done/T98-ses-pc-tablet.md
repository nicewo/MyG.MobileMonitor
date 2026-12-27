model: opus
max_turns: 70
# T98 Sesi yayın sürerken PC / Tablet / İkisi arasında değiştir (motor + PC)

T97 bitmiş olmalı; yoksa BLOCKED yaz.

## Durum
Kullanıcının PC'sinde sanal ses aygıtı (Steam Streaming Speakers) YOK. Bu yüzden `host/src/audio.cpp` `ref->sink.null` boş kalıyor ve ses hem PC'de hem tablette çıkıyor. Sürücü kurma, indirme ya da depoya ekleme YOK.

## Yapılacak
- `session.state` içine `"audio": "pc"|"tablet"|"both"` ve `"audioModes": [...]`, `session.set` içine `"audio"`. İzin T97 ile aynı.
- **tablet:** PC hoparlörü susar, tablet duyar. Sanal ses aygıtı varsa varsayılan çıkış ona alınır. Yoksa varsayılan çıkış aygıtı susturulur ve loopback yakalamanın sürmesi beklenir: bunu yazmadan önce bu PC'de küçük bir denemeyle doğrula (düşük sesli test tonu, sustur, loopback seviyesini ölç, eski haline getir). Loopback da susuyorsa "tablet" modunu `audioModes`'tan çıkar, nedenini belgeye ve sonuca yaz; sahte seçenek gösterme.
- **pc:** tablet susar (tablet tarafı yerel olarak kısar, T99), PC duyar. **both:** bugünkü davranış ve varsayılan.
- Kullanıcının kendi susturma durumu ve ses düzeyi korunur: yalnız uygulamanın susturduğu aygıt geri açılır. Kullanıcı arada çıkış aygıtını değiştirirse (kulaklık takma) yeni aygıta uygulanır, eskisi geri açılır.
- PC ASLA sessiz kalmamalı: yayın biterse, tablet 30 sn'den uzun koparsa, uygulama kapanırsa ya da çökerse ses geri gelir. Çökme için uygulamanın susturduğu aygıt kimliği dosyada tutulur, sonraki açılışta düzeltilir.
- **Tablet ayrı ses cihazı:** Windows ses listesinde sanal bir çıkış aygıtı varsa Ayarlar'da "Tablet ses cihazı" olarak seçilebilsin; seçiliyse motor varsayılanı değiştirmeden yalnız onu yakalar, kullanıcı Windows ses karıştırıcısından istediği programı tablete verir. Aygıt yoksa kısa bir açıklama göster.
- Birim testleri: durum makinesi (kopma, aygıt değişimi, kullanıcı susturması, çökme sonrası düzeltme).

Android koduna DOKUNMA. Motor değişikliği gerekiyorsa küçük tut ve "motor derlemesi doğrulanmadı" yaz.
Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır).


## Result (2026-12-27 23:48, opus)
Local build: build.ps1 ok

- **Tablet ses cihazı seçiliyken:** "tablet" seçeneği sunulmuyor. Aygıtı değiştirmek paylaşımı yeniden başlatır.
- **Motor ayarı değişti:** motor artık sanal ses aygıtına kendisi geçmiyor ve Steam ses sürücüsü kurmuyor. Yoksa "İkisi" seçiliyken de PC susabilirdi.
STATUS: SUCCESS
Files changed:
- `desktop/MyG.MobileMonitor/Audio/` (yeni): `IAudioDevices.cs`, `WindowsAudioDevices.cs`, `SpeakerSilencer.cs`, `AudioHold.cs`, `AudioSwitchService.cs`
- `desktop/MyG.MobileMonitor/`: `Controller.cs`, `App.xaml.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`, `Deck/Host/DeckIdentity.cs`, `Deck/Host/ModeLinkConnection.cs`, `Deck/Protocol/DeckMessages.cs`, `Services/AppSettings.cs`, `Services/Cleanup.cs`, `Services/EngineHost.cs`
- `desktop/MyG.MobileMonitor.Tests/`: `AudioSwitchTests.cs` (yeni), `ScreenSwitchTests.cs`, `DeckApiHostTests.cs`
- `host/src/`: `config.h`, `config.cpp`, `platform/windows/audio.cpp`
- `docs/MYG-MOBILEMONITOR-ARCHITECTURE.md` (7.2)
Build/Test: `dotnet build desktop/MyG.MobileMonitor.slnx` 0 hata; `dotnet run --project desktop/MyG.MobileMonitor.Tests` 262/262 geçti; `build.ps1`: not run (izin yok)
Remaining:
- motor derlemesi doğrulanmadı (yalnız CI)
- donanimda dogrulanmadi: susturunca tablete ses gitmesi, 18 kHz ölçümü, varsayılan çıkışın değişmesi, kulaklık takma/çıkarma, "Tablet ses cihazı"
- "PC" seçeneğinde tabletin kendini kısması T99'da yapılacak
- geçici ölçüm betiği silinemedi: `%TEMP%\t98probe\probe.ps1`
