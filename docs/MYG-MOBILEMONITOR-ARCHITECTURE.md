# MyG MobileMonitor — Hedef Mimari ve Geliştirme Şartnamesi

> Durum: Tasarım/mimari kararı. Bu doküman backend implementasyonu değildir. Claude veya geliştirici, kodlamaya başlamadan önce mevcut davranışları doğrulamalı ve aşamalı ilerlemelidir.
> Hedef: Tek ürün içinde **Monitor Mode** ve **Deck Mode** sunmak; mevcut ek monitör akışını korurken güvenli, cihaz profilli bir kontrol paneli eklemek.

## 1. Ürün hedefi

MyG MobileMonitor, Android telefon/tabletleri Windows PC için iki farklı amaçla kullanır:

- **Monitor Mode:** Mevcut Apollo tabanlı yayın motoru ve Artemis/Moonlight tabanlı Android istemci ile Android cihazı Windows'a ek ekran olarak bağlar.
- **Deck Mode:** Android cihazı PC sistem izleme, performans dashboard'u, kısayollar ve kontrollü PC işlemleri için dokunmatik kontrol yüzeyine dönüştürür.

Bunlar iki ayrı uygulama olmayacaktır. Tek uygulama, tek cihaz yönetimi ve ortak tasarım sistemi bulunacaktır. Her eşleşmiş Android cihaz kendi kullanım moduna ve otomasyon profiline sahip olabilir. Aynı anda birden fazla cihazın farklı modlarda çalışması desteklenmelidir.

PhoneBox yalnızca ürün fikri/işlev karşılaştırması için referanstır. Kod, marka, ekran tasarımı veya özgün varlıklar kopyalanmayacaktır.

## 2. Mevcut repository gerçekleri

Aşağıdaki bilgiler mevcut kaynak dosyalarından doğrulanmıştır:

| Alan | Mevcut durum |
|---|---|
| Windows uygulaması | `desktop/MyG.MobileMonitor`, C# / WPF, `.NET 10 Windows` |
| Android uygulaması | `android/`, Java + NDK; Artemis/Moonlight tabanlı |
| Yayın motoru | `host/`, Apollo/Sunshine tabanlı |
| Sanal ekran | SudoVDA sürücüsü |
| Windows ana kontrol sınıfı | `Controller.cs` |
| Motor HTTP API sarmalayıcısı | `Services/EngineApi.cs` |
| Kalıcı Windows ayarları | `Services/AppSettings.cs`, `%ProgramData%\\MyGTech\\MobileMonitor\\app.json` |
| Android ana ekran Activity | `com.limelight.PcView` |
| Android PC keşfi | Mevcut `ComputerManagerService` / `DiscoveryService` ve mDNS altyapısı |
| Pairing | Windows tarafında PIN/QR-OTP akışı; Android tarafında mevcut pairing/certificate mekanizması |
| Android tema | `android/app/src/main/res/values/colors.xml` ve `styles.xml` içinde MYG renk token'ları zaten mevcut |
| Windows tema | `App.xaml` içinde MYG paleti ve temel kart/buton/input stilleri mevcut |

### 2.1 Kritik mevcut davranış

`Controller.RefreshDevicesAsync()` şu anda `EngineApi.GetDevicesAsync()` ile eşleşmiş cihazları okuduktan sonra, izinleri/virtual-display ayarları farklı olan cihazlar için `ConfigureAsMonitorAsync()` çağırıyor. Bu, salt liste yenileme fonksiyonunun yan etkili olmasına neden oluyor.

**İlk backend işi:** `RefreshDevicesAsync()` salt okunur hale getirilecek. Liste yenileme sırasında cihaz izinleri, ekran modu, pairing, bağlantı veya oturum durumu değiştirilmemeli. `ConfigureAsMonitorAsync()` yalnızca kullanıcı tarafından seçilmiş Monitor kurulum akışında, açık bir profil/izin kontrolünden sonra çağrılmalı.

`EngineApi.GetDevicesAsync()` motorun `api/clients/list` uç noktasındaki `named_certs` verisini okur. Bu, ağdaki tüm cihazların genel keşfi değildir; eşleşmiş cihaz envanteridir. Bu nedenle “keşfedildi” ve “eşleşti” aynı kavram olarak kullanılmamalıdır.

`EngineApi` mevcut motor API'sine `https://localhost:{WebPort}` üzerinden erişir. Sertifika doğrulama istisnası bu yerel motor bağlantısına özgü mevcut davranıştır. Yeni Deck ağ API'sine kopyalanmamalı; uzaktaki Android istemcide sertifika doğrulaması kapatılmamalıdır.

`AppSettings` şu anda makine kapsamlı DPAPI ile API parolasını korur ve uygulama ayarlarını JSON dosyasına yazar. Yeni cihaz profili deposu bu mevcut ayar dosyasını kontrolsüz biçimde büyütmek yerine ayrı bir sürümlenebilir yapı olarak tasarlanmalı; dosya/SQLite kararı uygulama içindeki cihaz sayısı, atomik yazma ve migration ihtiyaçları incelenerek verilmelidir.

## 3. Temel tasarım ilkeleri

1. Keşif, eşleştirme, yapılandırma ve oturum başlatma birbirinden bağımsız aşamalardır.
2. Keşif salt okunurdur; cihaz bulmak hiçbir zaman otomatik pairing veya izin değişikliği başlatmaz.
3. Yeni bulunan cihazlarda otomatik başlatma varsayılan olarak kapalıdır.
4. Otomatik başlatma yalnızca daha önce eşleştirilmiş, kriptografik kimliği doğrulanmış ve kullanıcı tarafından açıkça izin verilmiş cihazlarda çalışır.
5. IP adresi, hostname veya mDNS servis adı cihaz güven kimliği değildir.
6. Monitor ve Deck servisleri birbirinden bağımsız çalışır. Deck, sanal monitör sürücüsüne veya yayın motorunun açık olmasına bağlı değildir.
7. Mevcut Monitor akışı geriye dönük uyumlu kalır; refactor küçük ve test edilebilir adımlarla yapılır.
8. Kullanıcıya her bağlantı adımında tekrar tekrar onay sorulmaz. Kullanıcının verdiği açık profil izni saklanır; kapsamı dışındaki riskli işlemler için ayrıca onay alınır.
9. Varsayılan çalışma alanı yerel ağdır. Bulut hesabı, WAN erişimi, port yönlendirme veya uzaktan erişim zorunlu değildir.
10. Android tarafında mevcut Java/NDK ve streaming altyapısı korunur. Tüm Android uygulaması yeniden yazılmaz.

## 4. Cihaz yaşam döngüsü ve durum modeli

Cihaz yönetimi tek bir “bağlı/bağlı değil” boolean'ına indirgenmemelidir.

Önerilen kavramsal durumlar:

- **Discovered:** mDNS/ADB/USB keşfiyle bulundu; henüz güven ilişkisi yok.
- **Paired:** Kullanıcı doğrulamasıyla eşleşti; aktif oturum olmayabilir.
- **Connecting:** Seçili moda ait bağlantı kuruluyor.
- **ActiveMonitor:** Monitor oturumu aktif.
- **ActiveDeck:** Deck oturumu aktif.
- **Offline:** Daha önce bilinen cihaz şu anda erişilemiyor.
- **NeedsAttention:** Kimlik uyuşmazlığı, izin, sürüm veya bağlantı hatası gibi kullanıcı müdahalesi gereken durum.

Bu durumlar UI'da net rozetlerle ve kısa açıklamalarla gösterilmelidir. “Keşfedildi” cihazı eşleşmiş gibi göstermeyin.

### 4.1 Keşif kaynakları

- **Wi-Fi:** Android NsdManager/mDNS ve Windows tarafında uygun DNS-SD/mDNS keşfi.
- **USB:** Mevcut ADB/UsbLink altyapısı ve ADB cihaz bağlanma/ayrılma olayları.
- **Manuel ekleme:** IP/hostname ile ekleme yalnızca bağlantı denemesi/keşif girdisi olabilir; tek başına güven oluşturmaz.

Sürekli geniş port aralığı taraması yapılmamalıdır. Keşif düşük maliyetli, olay odaklı ve iptal edilebilir olmalıdır. UI'da manuel yenileme bulunmalı; arka plan keşfi yalnızca listeyi güncellemeli, hiçbir cihazı otomatik yapılandırmamalıdır.

## 5. Cihaz bazlı profil ve otomatik başlatma

Her eşleşmiş cihaz için bir `DeviceProfile` tutulmalıdır. Önerilen alanlar:

| Alan | Açıklama | Varsayılan |
|---|---|---|
| `DeviceId` | Pairing sırasında doğrulanan kalıcı cihaz kimliği | Zorunlu |
| `DisplayName` | Kullanıcının verdiği cihaz adı | Cihaz adı |
| `PreferredMode` | `Monitor` veya `Deck` | `None` / kullanıcı seçimi |
| `AutoStartWhenDiscovered` | Cihaz görünür ve doğrulanmış olduğunda seçili modu otomatik başlat | `false` |
| `PreferredTransport` | `Auto`, `WiFi`, `USB` | `Auto` |
| `AutoReconnect` | Beklenmeyen kopmada sınırlı yeniden bağlanma | `false` |
| `StartWithWindows` | Windows açılışında bu cihaz için oturum dene | `false` |
| `LastKnownTransport` | Son başarılı bağlantı türü | null |
| `ProfileVersion` | Şema/migration sürümü | 1 |

Örnek kullanıcı senaryosu:

1. Kullanıcı bir tableti PIN/QR ile eşleştirir.
2. Cihaz kartında **Monitor** modunu seçer.
3. “Bu cihaz bulunduğunda otomatik bağlan” seçeneğini açar.
4. İsteğe bağlı olarak bağlantı türünü USB, Wi-Fi veya Otomatik seçer.
5. Tablet sonraki sefer USB/Wi-Fi üzerinden göründüğünde kimliği doğrulanır; izinli profil varsa Monitor bağlantısı başlatılır.
6. Kullanıcı profili kapatırsa cihaz sadece listelenir, otomatik oturum başlamaz.

Otomatik başlatma kararı yalnızca şu koşulların tamamında true olabilir:

- Cihaz önceden eşleştirilmiştir.
- Pairing'de kaydedilen kriptografik kimlik doğrulanmıştır.
- `AutoStartWhenDiscovered == true`.
- `PreferredMode` geçerli ve kullanıcı tarafından seçilmiştir.
- Seçilen taşıma türü profil politikasıyla uyumludur.
- Aynı cihaz için devam eden bir bağlantı/başlatma işlemi yoktur.
- İlgili modun gereksinimleri sağlanmıştır.

Yeni cihaz keşfi hiçbir koşulda otomatik pairing başlatmaz. Otomatik yeniden bağlanma sınırlı exponential backoff ve retry limiti kullanmalıdır; sonsuz/agresif döngü yoktur.

## 6. Modlar ve oturum yöneticisi

Önerilen bileşenler:

- `DeviceDiscoveryService`: Wi-Fi/mDNS ve USB/ADB keşfi; salt okunur cihaz gözlemi.
- `PairingService`: Kullanıcı onayıyla pairing, kimlik doğrulama ve anahtar/sertifika saklama.
- `DeviceProfileStore`: Profil okuma/yazma, migration, atomik güncelleme.
- `DevicePolicyService`: Auto-start ve auto-reconnect kararları.
- `DeviceSessionManager`: Cihaz başına oturum yaşam döngüsü ve mod geçişi.
- `IModeSession`: Monitor ve Deck oturumlarının ortak yaşam döngüsü sözleşmesi.
- `MonitorSession`: Mevcut Apollo/SudoVDA/EngineApi akışına adaptör.
- `DeckSession`: Deck API bağlantısı ve widget/control oturumu.
- `DeckApiHost`: Windows uygulaması içinde çalışan bağımsız yerel ağ API sunucusu.
- `MonitoringService`: PC sensörlerinin tek merkezden toplanması.
- `WidgetEngine`: Widget tanımı, veri aboneliği ve güncelleme.
- `CommandService`: Beyaz listeye alınmış, izin kontrollü komutlar.

İlk sürümde ayrı Windows Service kurmak önerilmez. Deck API ve collector, WPF uygulaması içinde bağımsız servis/modül olarak başlatılıp durdurulabilir. İleride kullanıcı ihtiyacı ve yaşam döngüsü gerektirirse Windows Service'e ayrıştırma değerlendirilebilir.

### 6.1 Mod geçişi

Monitor → Deck veya Deck → Monitor geçişi:

1. Kullanıcının hedef modu ve profil izinleri doğrulanır.
2. Mevcut oturum kontrollü biçimde durdurulur.
3. Hedef modun önkoşulları kontrol edilir.
4. Yalnızca hedef moda ait yapılandırma uygulanır.
5. Hedef oturum başlatılır.
6. Başarısızlıkta profil tercihi kaybolmaz; mümkünse eski oturuma rollback denenir.
7. UI hata nedenini ve uygulanabilir aksiyonu gösterir.

Profil seçimi ile oturumun anlık durumu ayrı tutulmalıdır. Oturum başlatılamadı diye kullanıcının tercih ettiği mod otomatik değiştirilmemelidir.

## 7. Monitor Mode

Mevcut Monitor altyapısı korunmalıdır:

- Apollo/Sunshine tabanlı host.
- SudoVDA sanal ekran sürücüsü.
- Android Artemis/Moonlight tabanlı stream client.
- Dokunmatik/fare/klavye geri beslemesi.
- Mevcut QR/PIN eşleştirme ve USB/Wi-Fi akışı.

Refactor sırasında `Controller.StartAsync()`, `StopAsync()`, `PairAsync()`, `EngineApi` ve USB bağlantı akışı için regresyon testleri yazılmalı veya manuel test senaryoları oluşturulmalıdır.

`ConfigureAsMonitorAsync()` yalnızca Monitor oturumunun açık kurulum aşamasında kullanılmalıdır. Deck moduna alınan cihaza Monitor izinleri veya `always_use_virtual_display` ayarı otomatik uygulanmamalıdır.

### 7.1 Yayın sürerken Genişlet / Yinele (karar, Aralık 2026)

Windows ekran düzenine (Win+P, `SetDisplayConfig`) dokunulmaz, sanal ekran kaldırılmaz. Yalnız motorun **yakaladığı** ekran değişir; yayın kopmaz.

**Motor.** `GET /api/display` → `{session, selected, captured, sessions}`; `POST /api/display {"name": "\\\\.\\DISPLAY1"}` ekranı adıyla seçer, boş ad sanal ekrana döner. Yalnız bu PC'den ve web API oturumuyla çağrılabilir.

- Seçim, yakalama yeniden başlasa da (UAC, kilit, çözünürlük) korunur. Seçilen ekran bağlı değilse sanal ekrana dönülür, ekran geri gelirse yeniden ona geçilir. Yayın oturumu (`terminate`) bitince silinir; kopan cihazın oturumu ve sanal ekranı sürer.
- **Tek yakalama:** bütün oturumlar aynı yakalamayı paylaşır, bir tabletin ekranı ayrı değiştirilemez. Bu yüzden ikinci oturum açıkken geçiş reddedilir. Yinele açıkken bağlanan ikinci tablet de aynı ekranı görür. `Ctrl+Alt+Shift+F1..F12` kısayolu bu denetimden geçmez.
- **Ekran kartı:** kodlayıcı yayın ortasında değişemez. Seçilen ekran, etkin kodlayıcının kullanamadığı başka marka bir karta bağlıysa motor seçimi bırakıp sanal ekrana döner, PC uygulaması hatayı bildirir.
- Dokunma, fare ve kalem koordinatları (`make_port`) ve siyah şerit, yakalama her açıldığında yeni ekrandan hesaplanır.

**Protokol** (`/mode/v1`): PC → tablet `session.state {display: "extend"|"mirror", screen, screens: [{id, name, primary}], canSwitch}`; tablet → PC `session.set {display, screen?}`. `screen` verilmezse Windows ana ekranı. `session.state` gelmesi yetenek bildirimidir. Yanıt, `replyTo` taşıyan `session.state` ya da `error`'dur.

**İzin.** `CanControlPc` kapalıysa reddedilir. Hiç karar verilmemişse (`null`) Monitör cihazı değiştirebilir, çünkü yayında zaten fare ve klavye izni taşır; Deck cihazı değiştiremez.

**PC** (`Screens/`): `WindowLayout` yerleşim hesabı, `MirrorHold` süre durum makinesi, `DesktopScreens` Windows çağrıları, `ScreenSwitchService` akış.

- Yinele: önce motorun yeni ekranı açtığı doğrulanır, sonra sanal ekrandaki pencereler ve imleç taşınır. Simge durumundaki, tam ekran ve yanıt vermeyen pencereler atlanır.
- Genişlet: hâlâ açık olan ve kullanıcının yerini değiştirmediği pencereler geri konur.
- Kopunca seçim 10 dakika saklanır. Hemen Genişlet'e dönülen durumlar: PC'den bağlantıyı kesmek, moddan çıkmak, tabletten uygulamayı sonlandırmak (`cancel`), seçimi yapan yokken başka tabletin bağlanması.
- Tablet yayın ekranını oturumu sonlandırmadan kapatırsa motor bunu Wi-Fi kopmasından ayıramaz; 10 dakikalık süre işler. Hemen dönmek isteyen istemci önce `session.set {display: "extend"}` gönderir.

### 7.2 Sesin yönü: PC / Tablet / İkisi (karar, Aralık 2026)

`session.state` içinde `audio: "pc"|"tablet"|"both"` ve `audioModes: [...]`, `session.set` içinde `audio?` (tek başına da gönderilebilir). İzin 7.1 ile aynıdır. PC'nin hoparlörü tek olduğu için seçim bütün tabletlere ortaktır. `audioModes` boşsa cihaz sesi değiştiremez (izin yok ya da yayın almıyor).

- **both** (varsayılan): bugünkü davranış. **pc:** tablet kendi çıkışını kısar, PC tarafında bir şey değişmez. **tablet:** PC hoparlörü susar.
- **Susturma yöntemi:** hoparlöre ulaşmadığı bilinen bir sanal aygıt (Steam Streaming Speakers, VB-Audio Virtual Cable, Virtual Audio Driver) varsa varsayılan çıkış ona alınır. Yoksa varsayılan çıkış susturulur. Sürücü kurulmaz; motorun sanal aygıta kendi geçişi ve Steam sürücüsü kurması `sunshine.conf` ile kapatılır (`virtual_sink = none`, `install_steam_audio_drivers = disabled`).
- **Loopback ölçümü:** susturulan aygıtta yakalamanın sürdüğü varsayılmaz. Aygıt yayında ilk kez görülünce uygulama yaklaşık 18 kHz, -50 dBFS bir ton çalar, loopback'te arar, sonra susturup yeniden arar (PC sesi bir kez yarım saniyeden kısa kesilir). Yakalama susuyorsa ya da ölçülemiyorsa `tablet`, `audioModes`'a girmez; nedeni Deck kaydına yazılır. Olumlu sonuç saklanır, yeniden ölçülmez.
- **Elle deneme yapılmadı:** T98 sırasında ölçüm betiğini bu PC'de çalıştırma izni yoktu. Bu PC'nin aygıtında sonucun ne olduğu donanimda dogrulanmadi; ilk yayında Deck kaydındaki "Ses:" satırı gösterir.
- **Geri açma:** yapılan her değişiklik önce `audio-restore.json` dosyasına yazılır; yazılamazsa susturulmaz. Yayın bitince, paylaşım ya da program kapanınca hemen, bütün tabletler koparsa 30 sn sonra geri açılır. Çökmeden sonra bir sonraki açılışta düzelir. Susturulmuşken çekilen kulaklık yeniden takılınca açılır. Kopan tablet 10 dakika içinde dönerse seçim sürer.
- **Kullanıcının ayarı:** ses düzeyine dokunulmaz. Kullanıcının önceden susturduğu aygıt sonunda da susturulmuş kalır. Kullanıcı (ya da Deck'teki ses düğmesi) susturmayı kaldırırsa durum `both` olur. Çıkış aygıtı değişirse 3 sn içinde yenisi susturulur, eskisi açılır; yenisi susturulamıyorsa `both`'a dönülür.
- **Tablet ses cihazı** (Uygulama tercihleri): seçilen sanal çıkış motora `capture_sink` ile verilir; motor varsayılanı değiştirmeden yalnız onu yakalar, aygıt yoksa varsayılan çıkışa döner. Seçim değişince paylaşım yeniden başlar. Bu durumda `tablet` seçeneği yoktur: PC hoparlöründeki sesi zaten tablet duymaz.

- **Deck modu:** yayın yokken ses ayrı bir oturumdan (`/audio/v1`) gider; motor çalışmaz. Seçim, susturma, geri açma ve süreler yukarıdakiyle aynı durum makinesidir. Aynı anda tek tablet dinler; yayın başlayınca Deck oturumu kapanır. Protokol: backend planı 7.4. Ses ve gecikme donanimda dogrulanmadi.

**PC** (`Audio/`): `AudioHold` süre durum makinesi, `SpeakerSilencer` susturma ve geri açma, `WindowsAudioDevices` Windows çağrıları, `AudioSwitchService` akış, `SessionControl` ekran ve ses isteğini birleştirir.

### 7.3 Kablo / Wi-Fi geçişi (karar, Aralık 2026)

Kablo çekilince yayın ekranı kapanmaz; aynı oturum PC'nin Wi-Fi adresinden sürer (`resume`). Kablo takılınca aynı yoldan geri döner. donanimda dogrulanmadi, motor derlemesi doğrulanmadı.

**Tablet** (`LinkRoaming` durum makinesi, `GameLink` ağ ve ekran)

- Android, USB ağının kapanmasını `NetworkCallback` ile bildirmez. Yayın kablodayken arayüz 0,5 sn'de bir yoklanır (bütün API sürümlerinde aynı). Wi-Fi değişimi `NetworkCallback` ile gelir.
- İlk deneme hemen, sonra 0,5 / 1 / 2 / 3 sn arayla, toplam 30 sn. Ardından hata ekranı ve "Yeniden bağlan". Yanıtsız kalan deneme 10 sn'de bırakılır. 10 sn'den kısa süren bağlantı süreyi baştan başlatmaz.
- Adresler: PC'nin bildirdikleri (saklanır), yayının başladığı adres, bulunamazsa mDNS. Hepsi yalnız ipucudur; PC, sabitlenen sertifikayla doğrulanır.
- Yeniden bağlanılmaz: kullanıcı kestiyse, PC yayını bilerek bitirdiyse, kod çözme hatasında.
- Kabloya dönüş: USB ağı 5 sn durduktan ve kablodaki PC yanıt verdikten sonra. Son 1 dakikada iki geçiş olduysa ya da kabloya geçiş başarısızsa 5 dakika Wi-Fi'de kalınır. Ayar: "Kablo takılınca kabloya geç".
- PC, USB ağını açmak için tablette Ayarlar'ı öne getirir. Kablo son 60 sn içinde takıldıysa yayın ekranı kapanmaz, en çok 30 sn askıda bekler (`Game` artık `noHistory` değildir; diğer durumlarda arkada kalınca eskisi gibi kapanır).
- Bit hızı: Wi-Fi'de tabletin ayarı, PC'nin Wi-Fi tavanını (`wifiMaxKbps`) aşamaz. FEC oranı motorda geneldir, USB modunda %10 kalır.

**Protokol:** `session.state` içine isteğe bağlı `addresses: [...]` ve USB modunda `wifiMaxKbps` eklendi. Eski uygulama yok sayar.

**PC:** `LocalAddresses` adresleri seçer (ağ geçidi olan ya da USB ağına ait IPv4). Karttaki USB / Wi-Fi bilgisi mod oturumunun PC tarafındaki adresinden gelir. `TetherLoss`: ağ kaybı, cihaz adb'de takılıyken art arda iki taramada görülürse kopma sayılır; kablo çekmek hata ya da bekletme değildir. Yayın sürerken uygulama güncellenmez ve bağlantı ekranı açılmaz.

**Motor**

- Sanal ekran için ek süre gerekmedi: "Masaüstü" ve "Virtual Display" uygulamalarında `terminate_on_pause` kapalıdır. Son istemci kopunca oturum duraklar, sanal ekran oturum bitirilene kadar kalır (30 sn'den uzun).
- `resume` isteyen cihazın eski oturumu varsa beklenmeden kapatılır (`ping_timeout` 10 sn).
- Aynı cihazın yarım kalmış `resume` isteği yenisiyle değiştirilir; eskiden 10 sn boyunca eski anahtar geçerli kalıyordu.
- 7.1'deki 10 dakika ve 7.2'deki 30 sn değişmedi: geçiş bu sürelerin içinde kaldığı için ekran seçimi korunur, ses PC'ye dönmez.

## 8. Deck Mode — hedef mimari

Deck, yayın motorundan bağımsız olmalıdır. Sunshine/Apollo kapalıyken de sistem izleme ve kontrol paneli çalışabilmelidir.

### 8.1 Haberleşme

Önerilen ilk yaklaşım:

- Windows üzerinde yerel Deck API host.
- Android ile çift yönlü **WSS (TLS WebSocket)** veri kanalı.
- İlk eşleştirme/oturum açma için gerektiğinde HTTPS endpoint'leri.
- LAN-only varsayılan erişim.
- Servis keşfi mDNS olabilir; güven kararı yalnızca kriptografik doğrulamadan sonra verilir.
- Mesajlarda protokol sürümü ve cihaz kimliği bulunur.

WebSocket mesajları versiyonlu bir envelope kullanmalıdır:

```json
{
  "version": 1,
  "messageId": "uuid",
  "type": "telemetry.snapshot",
  "timestampUtc": "ISO-8601",
  "payload": {}
}
```

Önerilen mesaj grupları:

- `session.hello`, `session.auth`, `session.ready`, `session.close`
- `telemetry.subscribe`, `telemetry.snapshot`, `telemetry.delta`
- `widget.command`, `widget.state`
- `command.request`, `command.result`
- `profile.get`, `profile.update`
- `error`, `ping`, `pong`

Payload'lar tipli DTO/record modelleriyle tanımlanmalı; rastgele JSON alanlarıyla gevşek bir protokol oluşturulmamalıdır.

### 8.2 Sistem izleme

Tek bir collector aynı sensörü bir kez örneklemeli ve birden fazla widget'a dağıtmalıdır. Her widget'ın bağımsız olarak WMI/PDH/GPU sorgusu başlatmasına izin verilmemelidir.

Başlangıç veri seti:

- CPU kullanım yüzdesi ve frekans (uygun API ile).
- RAM toplam/kullanılan/boş.
- GPU yükü, bellek ve sıcaklık (donanım/API destekliyorsa).
- Disk kullanım/aktivite.
- Ağ upload/download hızı.
- CPU/GPU sıcaklığı yalnızca sensör erişimi mevcutsa.

Örnekleme önerisi (ölçümle ayarlanmalı):

- CPU/RAM: yaklaşık 1 saniye.
- GPU/disk/ağ: yaklaşık 1 saniye veya ihtiyaca göre.
- Sıcaklık: donanım sağlayıcısının güvenilir ve makul aralığında.
- Yalnızca değişen değerleri delta olarak gönder.
- Android'e görünür/aktif widget'ların ihtiyaç duyduğu veriyi gönder.
- Grafik geçmişi sınırlandırılmalı; sınırsız RAM birikimi olmamalı.
- Veri kaynağı mevcut değilse sahte değer yerine `unavailable` durumu gösterilmeli.

### 8.3 Widget sistemi

İlk widget seti:

1. CPU kullanım kartı
2. GPU kullanım kartı
3. RAM kartı
4. Sıcaklık kartı
5. Disk kartı
6. Ağ upload/download kartı

Sonraki aşamalar:

- Canlı çizgi grafikler ve geçmiş aralık seçimi.
- Uygulama başlatma kısayolları.
- Ses mikseri / uygulama ses seviyeleri.
- Medya kontrolü.
- Kullanıcı tanımlı butonlar.
- MQTT/Webhook/Home Assistant entegrasyonları.

Widget tanımı; kimlik, tip, başlık, boyut, yerleşim, veri kaynağı, yenileme tercihi ve izin gereksinimlerini tanımlamalıdır. Android renderer bu modeli native Android View/Canvas/RecyclerView gibi mevcut Java teknolojileriyle göstermelidir. İlk sürümde WebView tabanlı tüm ekranı web uygulamasına dönüştürmek önerilmez.

Deck çalışma alanları aynı uygulama içinde hazır sayfa gruplarıdır:

- **Monitoring:** CPU/GPU/RAM/sıcaklık/ağ.
- **Control:** Kısayollar, uygulama açma, ses/medya.
- **Custom:** Kullanıcının düzenlediği widget yerleşimi.

Bunlar ayrı uygulama veya ayrı backend değildir.

### 8.4 Deck profili, yerleşim senkronizasyonu ve düzenleme (karar, Aralık 2026)

**Karar:** Deck profilleri, sayfalar ve widget yerleşimleri yalnızca PC'deki `WidgetEngine` içinde saklanır (tek doğru kaynak). Android bunları `DeckApiHost` üzerinden çeker, native olarak çizer; Android'de yapılan düzenlemeler PC'ye gönderilir ve PC'de kaydedilir. Böylece tek Deck profili hem PC'den hem telefondan düzenlenebilir ve birden fazla Android cihaz aynı profili kullanabilir.

| İşlem | PC | Android |
|---|---|---|
| Widget ekleme/silme | ✓ | ✓ |
| Sürükle-bırak yerleşim | ✓ | ✓ |
| Sayfa oluşturma | ✓ | ✓ |
| Hazır şablonlar | ✓ | ✓ |
| Sistem verisi toplama | ✓ | — |
| Panel görüntüleme | — | ✓ |
| Dokunmatik komutlar | — | ✓ |

Uygulama kuralları:

1. **Sürüm ve çakışma:** Her Deck profili artan bir `revision` taşır. `profile.update` mesajı `baseRevision` içerir; PC'deki sürüm farklıysa güncelleme `error` (conflict) ile reddedilir, istemci güncel profili alıp yeniden uygular. Kaydedilen her değişiklik bağlı tüm istemcilere `profile.changed` ile itilir. Sessiz üzerine yazma yoktur.
2. **Ekran sınıfına göre yerleşim:** Widget ve sayfa tanımları profilde ortaktır; yerleşim (`layout`) ekran sınıfına göre ayrı tutulur: `phonePortrait`, `phoneLandscape`, `tablet`. Bir sınıf için yerleşim yoksa widget sırasına göre otomatik dizilir.
3. **Cihaz–profil ataması:** `DeviceProfile` hangi Deck profilini kullandığını tutar (`DeckProfileId`). Varsayılan tek ortak profil; cihaz başına farklı profil atanabilir.
4. **Düzenleme yetkisi:** Görüntüleme her eşleşmiş ve Deck izni verilmiş cihaza açıktır. Düzenleme cihaz başına ayrı bir izindir (`CanEditDeck`, varsayılan kapalı; PC'den açılır).
5. **Komut güvenliği:** Android'den eklenen komut widget'ları yalnızca PC'deki allowlist'ten seçim yapabilir. İstemci komut metni, betik veya yeni komut tanımı gönderemez; PC, `widget.command` isteğini allowlist ve cihaz iznine göre doğrular.
6. **Bağlantısız durum:** Android son alınan profili önbellekte tutar ve salt okunur gösterir; düzenleme bağlantı varken yapılır. Telemetri yoksa kart `unavailable`/bağlantı yok durumunu gösterir, sahte değer gösterilmez.
7. **Şablonlar:** Hazır şablonlar (Monitoring, Control, Medya vb.) PC tarafında tanımlıdır; bir şablondan profil oluşturmak normal bir `profile.update` işlemidir.

Mesaj grupları buna göre genişler: `profile.list`, `profile.get`, `profile.update` (`baseRevision`), `profile.changed`, `profile.create`, `profile.delete`, `template.list`.

Fazlar: Faz 5 — profil alma/kaydetme ve sürüm kontrolü protokolü; Faz 6 — telemetri ve native widget çizimi; Faz 7 — PC ve Android'de sürükle-bırak düzenleyici, sayfa oluşturma, şablonlar.

## 9. Güvenlik modeli

- Her Android cihaz için kalıcı, benzersiz cihaz kimliği.
- İlk pairing QR/PIN ve mevcut güvenli pairing/certificate akışıyla.
- Uzak Deck oturumunda TLS sertifika doğrulaması zorunlu; self-signed sertifika kullanılacaksa ilk güvenli eşleştirmede fingerprint pinning/trust kaydı yapılmalı.
- Windows'ta gizli anahtarlar DPAPI; Android'de Android Keystore.
- Pairing iptali cihaz anahtarını/sertifikasını revoke etmeli.
- Cihaz kaldırma sonrası eski kimlikle yeniden bağlanma reddedilmeli.
- mDNS, IP ve hostname yalnızca adres bulma içindir; kimlik doğrulaması değildir.
- LAN dışından erişim, port yönlendirme ve bulut relay ilk sürümde kapalıdır.
- Deck komutları varsayılan kapalı veya en düşük yetkiyle başlamalı.
- Arbitrary PowerShell/CMD/script çalıştırma özelliği eklenmemeli.
- Komutlar tanımlı allowlist, parametre doğrulaması ve kullanıcı izinleriyle çalıştırılmalı.
- Hassas komutlar için kullanıcı onayı; her basit telemetry okuması için onay gerekmemeli.
- Rate limit, mesaj boyutu sınırı, oturum süresi ve replay koruması değerlendirilmelidir.
- Hata/log kayıtlarında parola, token, pairing secret veya özel anahtar yazılmamalıdır.

## 10. Android uygulama tasarımı

Mevcut Java/NDK/Artemis yapısı korunacak. Ana launcher deneyimi MobileMonitor ürününe ait bir MYG ana ekranına evrilecek; stream ekranı ve Artemis'in düşük seviye streaming/input kodu ayrı tutulacaktır.

### 10.1 Ana gezinme

Alt gezinme veya uyarlanabilir navigation rail:

- **Genel Bakış**
- **Cihazlar**
- **Deck**
- **Ayarlar**

Tablet yatay kullanımında iki kolonlu/rail düzeni, telefonda alt navigation tercih edilmelidir. Ekranlar farklı yoğunluklarda çalışmalı; sabit piksel boyutlarına bağımlı olmamalıdır.

### 10.2 Genel Bakış

- MYG MobileMonitor marka başlığı.
- PC bağlantı durumu.
- Aktif cihaz sayısı.
- Monitor/Deck oturum kartları.
- Son bağlantılar ve hızlı eylemler.
- Bağlantı yoksa anlaşılır boş durum ve “PC ekle” eylemi.

### 10.3 Cihazlar

Her cihaz kartında:

- Cihaz adı ve türü.
- Keşif/eşleşme/aktif durumu.
- Wi-Fi veya USB bağlantı türü.
- Gerekirse IP/son görülme bilgisi.
- Monitor ve Deck mod seçimleri.
- Profil/ayar menüsü.
- Otomatik başlatma anahtarı.
- Otomatik yeniden bağlanma anahtarı.
- Tercih edilen bağlantı türü.
- Cihazı kaldırma/eşleşmeyi iptal etme.

Keşfedilmiş ama eşleşmemiş cihaz kartında **Eşleştir** eylemi görünür. Otomatik başlatma seçeneği gösterilmez veya devre dışı bırakılır. Eşleştirme tamamlanmadan mod oturumu başlamaz.

### 10.4 Deck ekranı

- Üst bölüm: PC adı, bağlantı durumu, aktif profil.
- Sayfa seçimi: Sistem, Performans, Kısayollar, Medya, Özel Panel.
- Kart tabanlı widget grid.
- Widget düzenleme/ekleme ilk sürümden sonraki aşama olabilir.
- Veri yoksa loading/error/unavailable durumları açıkça ayrılır.
- Dokunma hedefleri en az 48dp; tablet ve telefon yoğunluğuna göre responsive grid.

### 10.5 Ayarlar

- Görünüm: koyu tema varsayılan, sistem temasına uyum seçeneği.
- Bağlantı: Wi-Fi/USB, keşif, manuel yenileme.
- Güvenlik: eşleşmiş cihazlar, cihaz kaldırma, izinler.
- Deck: telemetri yenileme ve widget tercihleri.
- Hakkında/sürüm/güncelleme.

## 11. Windows uygulama tasarımı

Mevcut WPF uygulaması tek kontrol merkezi olarak kalır. Tasarım; mevcut `App.xaml` MYG token'larını geliştirerek uygulanmalı, event handler isimleri ve mevcut kontrol referansları korunarak küçük adımlarla ilerlenmelidir.

Ana gezinme önerisi:

- Genel Bakış
- Cihazlar
- Deck
- Ayarlar

Ana pencere dar ekranda mevcut işlevleri kaybetmemeli; geniş ekranda iki kolonlu cihaz/özet alanı kullanabilir. QR/PIN pairing akışı ayrı modal/panel olarak kalabilir.

Cihaz kartı; cihaz adı, durum, son görülme/bağlantı türü, Monitor/Deck seçimleri ve profil ayarlarına erişim sunmalıdır. Mod seçimi tek tıklamayla yapılabilir; ancak ilk defa mod için gerekli izinler kullanıcıya açıkça anlatılmalı ve onay alınmalıdır.

Windows uygulamasında mevcut paylaşımı başlat/durdur, QR, PIN, USB/Wi-Fi, log, güncelleme ve tray davranışları kaybolmamalıdır.

## 12. Görsel tasarım sistemi

Mevcut paletle uyumlu tasarım token'ları:

| Token | Renk | Kullanım |
|---|---|---|
| Background | `#15181C` | Ana arka plan |
| Surface | `#1F242B` | Kart/panel |
| Surface elevated | `#252C35` | Açılır alan/ikinci seviye kart |
| Border | `#2C333C` | İnce ayırıcı |
| Text primary | `#E8ECF1` | Ana metin |
| Text secondary | `#8B96A3` | Yardımcı metin |
| Electric blue | `#2E9BFF` | Birincil aksiyon/seçili durum |
| Blue pressed | `#1F7FDB` | Basılı durum |
| Burgundy | `#7D2942` | İkincil vurgu, kontrollü kullanım |
| Green | `#22C55E` | Bağlı/başarılı |
| Red | `#E5484D` | Hata/kaldırma/durdurma |
| Orange | `#FF8A1F` | Uyarı/dikkat |

Tasarım kuralları:

- Koyu antrasit temel, elektrik mavisi ana vurgu; bordo yalnızca ikincil vurgu.
- Her yüzeyi parlak/gradient yapmayın; kartlar düz, ince kenarlıklı ve net hiyerarşili olsun.
- Büyük başlıklar sınırlı; bilgi yoğunluğu iyi yönetilsin.
- İkonlar tutarlı outline/duotone ailesinden seçilsin.
- Durum yalnızca renkle anlatılmasın; metin/ikon da bulunsun.
- Gereksiz animasyon, sürekli parlayan efekt ve aşırı blur kullanılmasın.
- Android ve Windows aynı token isimlerini/renk değerlerini kullansın.
- Erişilebilir kontrast ve dokunma hedefleri korunmalı.

## 13. Veri modeli taslakları

Aşağıdaki modeller kavramsal sözleşmedir; mevcut sınıf isimleriyle çakışma kontrolü yapılarak uygulanmalıdır.

```csharp
public enum DeviceMode { None, Monitor, Deck }
public enum DeviceTransport { Auto, Wifi, Usb }
public enum DeviceLifecycleState
{
    Discovered, Paired, Connecting,
    ActiveMonitor, ActiveDeck, Offline, NeedsAttention
}

public sealed record DeviceProfile
{
    public required string DeviceId { get; init; }
    public required string DisplayName { get; set; }
    public DeviceMode PreferredMode { get; set; }
    public bool AutoStartWhenDiscovered { get; set; }
    public DeviceTransport PreferredTransport { get; set; } = DeviceTransport.Auto;
    public bool AutoReconnect { get; set; }
    public bool StartWithWindows { get; set; }
    public int ProfileVersion { get; set; } = 1;
}
```

Cihazın anlık IP'si veya bağlantı türü kalıcı cihaz kimliği yerine kullanılmamalıdır. Profile key, pairing'den gelen doğrulanmış kimliğe dayanmalıdır.

## 14. Geliştirme fazları

### Faz 0 — Mevcut davranışı sabitle
- Build/CI durumunu doğrula.
- Monitor başlat/durdur, QR/PIN, USB/Wi-Fi, disconnect/unpair, tray, update senaryolarını test et.
- Mevcut sınıfların sorumluluklarını çıkar.
- `RefreshDevicesAsync()` yan etkisini kaldırmadan önce davranış testi oluştur.

### Faz 1 — Güvenli cihaz envanteri
- `RefreshDevicesAsync()` salt okunur hale getir.
- UI'da paired cihaz listesi ile discovered cihaz listesini ayır.
- mDNS/ADB keşif adaptörlerini yalnızca cihaz listesi üretmek için kullan.
- Yeni cihazda pairing veya mod başlatma otomatik olmasın.

### Faz 2 — Profil ve politika
- `DeviceProfile` ve sürümlü profile store.
- Monitor/Deck seçimi.
- Auto-start, transport preference, auto-reconnect seçenekleri.
- Varsayılanlar kapalı.
- Cihaz kimliği doğrulaması ve profile matching.

### Faz 3 — Session manager ve Monitor adaptörü
- `IModeSession` sözleşmesi.
- Mevcut Monitor akışını `MonitorSession` adaptörüne taşı.
- Profil bazlı başlatma ve mod geçişi.
- Rollback ve hata durumları.

### Faz 4 — Deck bağlantı temeli
- Deck API host.
- Güvenli pairing-derived session authentication.
- WSS/TLS ve protokol versiyonu.
- Android'de bağlantı/oturum ekranı.

### Faz 5 — Telemetry ve widget renderer
- Tek merkezî collector.
- CPU/RAM/GPU/disk/network metrikleri.
- Android native widget grid ve temel grafikler.
- Backpressure, throttling ve sınırlı geçmiş.

### Faz 6 — Kontrol modülleri
- Allowlist komut servisi.
- Kısayol/uygulama açma.
- Ses ve medya kontrolü.
- Kullanıcı izin ekranları.

### Faz 7 — Widget editörü ve entegrasyonlar
- Sürükle-bırak yerleşim.
- Hazır çalışma alanları.
- MQTT/Webhook/Home Assistant gibi entegrasyonlar.

## 15. Kabul kriterleri

- Cihaz listesini yenilemek cihaz izinlerini veya mod ayarlarını değiştirmez.
- Yeni keşfedilen cihaz otomatik eşleştirilmez ve oturum başlatmaz.
- Kullanıcı açıkça seçmeden hiçbir cihaz Monitor/Deck moduna atanmaz.
- Auto-start yalnızca önceden eşleşmiş, kimliği doğrulanmış ve izinli cihazda çalışır.
- Kullanıcı profili kapattığında otomatik başlatma durur.
- Bir cihaz Deck modundayken diğer cihaz Monitor modunda çalışabilir.
- Deck, yayın motoru kapalıyken de çalışabilir.
- Deck uzaktan komutları allowlist ve izin kontrolü olmadan çalıştırılmaz.
- TLS sertifika doğrulaması uzaktaki Deck bağlantısında kapatılmaz.
- Mevcut Monitor akışı, USB/Wi-Fi pairing ve tray davranışı regresyona uğramaz.
- Android UI telefon/tablet boyutlarında kullanılabilir ve mevcut stream ekranını bozmaz.
- Telemetry aynı sensör için widget başına ayrı sorgu üretmez.

## 16. Claude için çalışma talimatı

1. İlk önce repository'nin güncel halini ve bu dokümanda adı geçen dosyaları tekrar oku. Bu dokümanı mevcut kodun yerine geçen gerçekmiş gibi kabul etme; hedef mimari ile mevcut davranışı ayır.
2. İlk yanıtında dosya bazlı uygulama planı, riskler ve etkilenecek mevcut sınıfları listele.
3. Kullanıcı onayı olmadan kapsamı büyütme veya büyük yeniden yazım yapma.
4. Önce Faz 0 ve Faz 1'i uygula. Her küçük adımda build/test sonucu ver.
5. `RefreshDevicesAsync()` içindeki otomatik `ConfigureAsMonitorAsync()` çağrısını kaldır; ancak Monitor kurulumunu kullanıcı seçimine bağlayacak akış hazır olmadan mevcut kullanıcıların Monitor bağlantısını bozma. Geriye dönük uyumluluk/migration kararını açıkça uygula.
6. Android tarafında mevcut Artemis/Moonlight stream kodunu değiştirmeden önce yeni ana ekranın hangi Activity/layout/resource dosyalarını etkileyeceğini belirle.
7. Dosya isimlerini ve namespace'leri gerçek repository yapısına göre doğrula; bu dokümandaki kavramsal isimleri zorunlu dosya yolu kabul etme.
8. Her faz sonunda değişen dosyaları, davranış farklarını, testleri ve kalan işleri raporla.
9. Kullanılmayan sahte backend, demo telemetri veya hardcoded cihaz durumu üretme.
10. Sonuçta README ve ekran görüntülerini yeni gerçek UI ile uyumlu olacak şekilde güncelle.

---
Bu belge ürün yönü ve hedef mimari için ana referanstır. Güvenlik, mevcut Monitor uyumluluğu ve kullanıcı kontrolü; özellik sayısından önce gelir.
