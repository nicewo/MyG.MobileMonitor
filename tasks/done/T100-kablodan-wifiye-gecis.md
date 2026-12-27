model: opus
max_turns: 80
# T100 Kablo çekilince yayını kapatmadan Wi-Fi'ye geç (kablo takılınca geri dön)

T97, T98 ve T99 bitmiş olmalı; yoksa BLOCKED yaz.

Kullanım: tablet masada USB kabloyla bağlı. Kullanıcı kabloyu çekip balkona çıkıyor; yayın kapanmadan, hiçbir şeye dokunmadan Wi-Fi'den sürmeli.

## Durum
- Kablo modu USB tethering ağıdır (rndis/ncm, `Services/UsbLink.cs`). Kablo çekilince arayüz ve PC'nin o adresi yok olur; yayın soketleri taşınamaz, YENİ adresle yeniden bağlanmak gerekir. Hedef: son kare ekranda kalarak genelde 3 sn içinde görüntünün gelmesi.
- Oku: `Game.java` (`connectionTerminated`, `conn.start`, yüzey ve çözücü ömrü), `ComputerManagerService.java` (satır ~627-690, adres sırası), `deck/ModeLink.java`, `nvstream/NvConnection`, `host/src/process.cpp` (`terminate_on_pause`, `pause`, `resume`, sanal ekranın kaldırılması), `host/src/stream.cpp` (ping zaman aşımı), `Controller.cs`, `UsbLink.cs` (`_hold`, yeniden bağlanma).

## Tablet
- USB ağı üzerinden yayın alırken arayüz gidince (`NetworkCallback`, API 21-23 için uygun yedek) zaman aşımını BEKLEME: hemen aynı PC'nin Wi-Fi adresini dene ve aynı oturuma `resume` ile bağlan. Sertifika sabitlemesi aynen kalır.
- PC'nin Wi-Fi/LAN adresi kablo takılıyken önceden öğrenilip saklanır (PC `session.state` içinde kendi LAN adreslerini bildirir; yedek: mDNS). Doğrulama yalnız sertifikayla.
- Tabletin Wi-Fi'si kapalıysa bunu KABLO TAKILIYKEN bir kez kısa yazıyla bildir: "Wi-Fi kapalı, kablo çekilirse bağlantı kopar".
- Geçişte `Game` ekranı kapanmaz, hata penceresi çıkmaz; son kare kararır, üstte "Wi-Fi'ye geçiliyor" yazar. Deneme aralığı 0,5 / 1 / 2 / 3 sn, toplam 30 sn; olmazsa mevcut hata ekranı ve "Yeniden bağlan" düğmesi.
- Klavye, yakınlaştırma, dokunma modu, ses modu ve Yinele/Genişlet seçimi korunur. Bağlantıyı kullanıcı kestiyse otomatik bağlanma yok.
- Wi-Fi'de bit hızı ayrı ayarlanıyorsa o ayar kullanılır; kablo değeri Wi-Fi'ye taşınmaz.
- Kablo geri takılınca: USB ağı hazır olup 5 sn kararlı kalınca kabloya döner, bu geçiş de aynı yolla. Ayar: "Kablo takılınca kabloya geç", varsayılan açık. Gevşek kabloda gidip gelmesin: 1 dakikada 2'den çok geçiş olursa 5 dakika Wi-Fi'de kal.
- Wi-Fi'den başka Wi-Fi'ye geçiş ve kısa Wi-Fi kopması da aynı yeniden bağlanma yolunu kullansın.

## PC ve motor
- Oturum kopunca SANAL EKRAN HEMEN KALDIRILMAMALI; yoksa pencereler dağılır. İstemci bilerek kapatmadıysa 30 sn bekle, aynı cihaz `resume` ederse aynı sanal ekranla sürsün. Süre dolarsa bugünkü davranış. `terminate_on_pause` ve oturum ömrünü koddan doğrula, değişikliği küçük tut.
- Aynı cihaz yeni adresten gelince ölü eski oturum ping zaman aşımını beklemeden kapatılır.
- T97 (10 dk ekran seçimi) ve T98 (30 sn ses koruması) ile çelişmemeli: geçiş sırasında ses PC'ye dönüp geri gelmesin.
- `UsbLink` kablo çekilmesini hata ya da "kullanıcı bekletti" saymamalı; kablo dönünce tethering'i her zamanki gibi açar. Cihaz kartında bağlantı türü (USB / Wi-Fi) güncellenir.

## Test
Saf durum makinesi ve birim testleri iki tarafta da: kablo gitti/geldi, Wi-Fi yok, adres değişti, gevşek kablo, kullanıcı kesti, süre doldu.

Motor bu PC'de derlenmiyor, yalnız CI'da: imzaları iki kez kontrol et, "motor derlemesi doğrulanmadı" ve "donanimda dogrulanmadi" diye yaz.
Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır).


## Result (2026-12-28 00:14, opus)
Local build: build.ps1 ok

- Android testi (android/app/src/test/java/com/limelight/): LinkRoamingTest.java (yeni), deck/SessionStateTest.java
- Belge: docs/MYG-MOBILEMONITOR-ARCHITECTURE.md (7.3), docs/MYG-MOBILEMONITOR-UI-DESIGN.md
Build/Test:
- dotnet build desktop/MyG.MobileMonitor.slnx: başarılı, 0 hata
- dotnet run --project desktop/MyG.MobileMonitor.Tests: 272 test, 0 başarısız
- build.ps1 ve Android derlemesi: not run (komut izni verilmedi); Java kodu derlenmedi, yalnız okunarak kontrol edildi
- Android JUnit (LinkRoamingTest, SessionStateTest): not run; build.ps1 de çalıştırmıyor
- motor derlemesi doğrulanmadı (yalnız CI'da derlenir)
Remaining:
- Kablo çekme/takma, geçiş süresi, son karenin ekranda kalması ve Ayarlar'dan yayına dönüş: donanimda dogrulanmadi.
- Kablo kaybı NetworkCallback ile değil, USB arayüzü 0,5 sn'de bir yoklanarak anlaşılıyor (Android tethering arayüzünü bildirmiyor). Wi-Fi değişimi NetworkCallback ile geliyor.
- Sanal ekran için 30 sn'lik ek süre yazılmadı: koda göre kopmada oturum duraklıyor, sanal ekran zaten kalıyor.
- PC USB ağını açarken tablette Ayarlar öne geldiği için Game'den noHistory kaldırıldı. Kablo takıldıktan sonraki 60 sn içinde yayın ekranı arkada kalırsa kapanmıyor, en çok 30 sn bekliyor.
- USB modunda FEC %10 motor genelinde geçerli; Wi-Fi'ye geçen yayında da %10 kalıyor, yalnız bit hızı 15 Mbps ile sınırlanıyor.
```
