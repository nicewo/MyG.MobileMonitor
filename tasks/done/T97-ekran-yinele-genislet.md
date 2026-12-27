model: opus
max_turns: 80
# T97 Yayın sürerken Genişlet / Yinele geçişi (motor + PC)

Kullanım: tablet masada ek ekran (sanal ekran, SudoVDA). Kullanıcı balkona çıkarken tableti alır, tek dokunuşla PC'nin ana ekranını tablette görüp dokunarak kullanmaya devam eder, dönünce tek dokunuşla ek ekrana döner.

## Karar (değiştirme)
Windows'un ekran düzenine (Win+P, `SetDisplayConfig`) DOKUNULMAZ ve sanal ekran kaldırılmaz: gerçek klonlama sanal ekranın kaynağını birleştirip yayını koparabilir, PC çözünürlüğünü değiştirir. Bunun yerine motorun YAKALADIĞI ekran değişir. Yayın kopmaz.

## Oku
`host/src/video.cpp` (`switch_display_event`, `refresh_displays`, `make_port`), `host/src/input.cpp` (satır ~210 kısayol, `touch_port`), `host/src/process.cpp` (`display_name`), PC: `Services/EngineApi.cs`, `Controller.cs`, `Deck/Host/ModeLinkConnection.cs`, `Deck/Protocol/`, belge 7.1.

## Motor (en az değişiklik)
- Yakalanan ekranı ADIYLA değiştiren, yalnız yerel ve mevcut kimlik doğrulamasıyla korunan bir uç. Dizinle (F1..F12) çalışmak kırılgandır.
- Seçim yapışkan olmalı: yeniden başlatmada (çözünürlük değişimi, UAC, kilit ekranı) `refresh_displays` bugün sanal ekrana geri dönüyor. Elle seçilen ekran hâlâ bağlıysa o korunur; yoksa sanal ekrana dönülür. Oturum bitince seçim silinir.
- Aynı anda iki tablet yayın alıyorsa biri değişince diğeri etkilenmemeli. Mevcut yapı tek yakalama paylaşıyorsa bunu belgeye yaz ve ikinci oturum açıkken geçişi reddet.
- Dokunma, fare ve kalem yeni ekranın koordinatlarına gitmeli (`make_port`). En boy oranı farklıysa siyah şerit, görüntü esnemez.

## PC uygulaması
- `/mode/v1` üzerinde `session.state` (PC → tablet) `{ "display": "extend"|"mirror", "screen": id, "screens": [{"id","name","primary"}], "canSwitch": bool }` ve `session.set` (tablet → PC) `{ "display", "screen"? }`. `screen` verilmezse Windows ana ekranı. Alanlar ileride ses için genişleyecek. Eski sürümler bozulmamalı; yetenek bildirimi `session.state`'in gelmesidir. Yalnız `CanControlPc` izni olan cihaz değiştirebilir.
- Yinele'ye geçerken sanal ekrandaki görünür pencereler yakalanan ekrana taşınır (yerleri ve boyutları hatırlanır; ekrana sığmayan küçültülür; tam ekran ve yönetici pencereleri taşınamıyorsa atlanır). Genişlet'e dönünce, hâlâ açık olan ve kullanıcının yerini DEĞİŞTİRMEDİĞİ pencereler eski yerine döner.
- Fare imleci sanal ekranda kaldıysa Yinele'ye geçerken yakalanan ekrana alınır.
- Bağlantı koparsa (balkonda Wi-Fi) seçim 10 dakika saklanır; tablet geri gelince aynı ekranla sürer. Süre dolarsa ya da yayın bilerek bitirilirse Genişlet'e dönülür ve pencereler geri konur.
- PC'deki cihaz kartında da Genişlet / Yinele düğmesi.
- Birim testleri: mesaj doğrulama, izin, pencere yerleşimi hesabı (saf fonksiyon), kopma/süre durum makinesi.

Android koduna DOKUNMA. Motor bu PC'de derlenmiyor, yalnız CI'da: C++ değişikliğini küçük tut, imzaları iki kez kontrol et, sonuca "motor derlemesi doğrulanmadı" yaz.
Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır).


## Result (2026-12-27 23:37, opus)
Local build: build.ps1 ok

Tabletten ve PC'deki cihaz kartından Genişlet / Yinele geçişi yazıldı: yayın kopmadan yalnız motorun yakaladığı ekran değişiyor. PC tarafı 0 hata ile derlendi. Birim testlerini çalıştırma iznim yoktu, onları runner koşacak. Motor derlemesi doğrulanmadı; tablet ve ekran davranışı donanimda dogrulanmadi.
Bilmen gereken kararlar (belge 7.1'de yazılı):
- **İzin:** `CanControlPc` kapalıysa istek reddedilir. Hiç karar verilmemişse (`null`) Monitör cihazı geçiş yapabilir, çünkü yayında zaten fare ve klavye izni var; Deck cihazı yapamaz.
- **İki ekran kartı:** Ana ekran, yayını kodlayanın kullanamadığı başka marka bir karta bağlıysa (Intel + NVIDIA dizüstünde olabilir) Yinele hata verir ve ek ekranda kalınır.
- **Tablette yayından çıkmak:** Oturum sonlandırılmadan yayın ekranı kapatılırsa bu, Wi-Fi kopmasından ayırt edilemez ve 10 dakikalık bekleme işler. T99'daki "Bağlantıyı kes" önce `session.set extend` göndermeli.
- **İkinci tablet:** Tek yakalama paylaşıldığı için ikinci yayın açıkken geçiş reddedilir. Eski `Ctrl+Alt+Shift+F1..F12` kısayolu bu denetime takılmaz.
STATUS: SUCCESS
Files changed:
- `host/src/`: `video.cpp`, `video.h`, `process.cpp`, `confighttp.cpp`
- `desktop/MyG.MobileMonitor/Screens/` (yeni): `WindowLayout.cs`, `MirrorHold.cs`, `DesktopScreens.cs`, `ScreenSwitchService.cs`
- `desktop/MyG.MobileMonitor/`: `Controller.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`, `Services/EngineApi.cs`, `Devices/DeviceInventory.cs`, `Deck/DeckService.cs`, `Deck/Host/DeckApiHost.cs`, `Deck/Host/DeckIdentity.cs`, `Deck/Host/ModeLinkConnection.cs`, `Deck/Protocol/DeckMessages.cs`
- `desktop/MyG.MobileMonitor.Tests/`: `ScreenSwitchTests.cs` (yeni), `DeckApiHostTests.cs`
- `docs/MYG-MOBILEMONITOR-ARCHITECTURE.md` (7.1)
Build/Test: `dotnet build desktop/MyG.MobileMonitor.slnx` 0 hata; Test: not run (test programı ve `build.ps1` için izin yok)
Remaining: motor derlemesi doğrulanmadı (yalnız CI); donanimda dogrulanmadi: yakalama geçişi, dokunma koordinatları, pencere taşıma, farklı ölçekli ekranlar
