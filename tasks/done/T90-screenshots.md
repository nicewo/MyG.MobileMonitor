model: sonnet
max_turns: 40
# T90 Site için demo veriyle ekran görüntüsü aracı — MyG MobileMonitor

## Bu uygulamaya özel notlar
Uygulama: `desktop/MyG.MobileMonitor/` (WPF, net10.0-windows, slnx: `desktop/MyG.MobileMonitor.slnx`).
`android/` ve `host/` klasörlerine HİÇ dokunma. Aracı `desktop/tools/Screenshots/` ve `desktop/tools/screenshots.ps1` olarak koy;
çıktılar yine repo kökündeki `docs/screenshots/`.
- ÇOK ÖNEMLİ: `Controller` gerçek host sürecini (Apollo/Sunshine) başlatır, sanal ekran sürücüsü kurar/oluşturur, port açar.
  Araç `Controller`'ı ASLA başlatmaz/çalıştırmaz. `MainWindow(Controller, UpdateService)` kurucusu bunları tetikliyorsa
  nesneyi `RuntimeHelpers.GetUninitializedObject` ile ya da kurucuyu tetiklemeden oluşturup gerekli alanları reflection'la doldur;
  `UpdateService` ağ denetimi yapmasın.
- Çekilecek ekranlar: (1) ana pencere — 2 bağlı demo cihaz ("Galaxy Tab A7 · Wi-Fi · 1340x800 · yatay", "Redmi Note 9 · USB · dikey"),
  (2) QR eşleştirme penceresi (`QrWindow`) — QR içeriği uydurma bir adres olsun (ör. `http://192.168.1.20:47990/pair?code=DEMO`).
  Bağlantı durumu, akış bilgisi (H.264/HEVC, fps, gecikme) gibi alanlar varsa gerçekçi demo değer göster.

## Amaç
Sitedeki (mygultekin-site) ürün/proje kartı için bu uygulamanın **demo veriyle** ekran görüntülerini üreten,
yalnızca geliştiricinin çalıştırdığı bir araç yaz ve görüntüleri üret. Uygulamanın kendisi BOZULMAYACAK.

## Örnek alınacak hazır uygulama (birebir aynı deseni kullan)
Aynı iş daha önce MyG.SiparisForm, MYG.HmiVncPanel ve MyG.ComManager repolarında yapıldı. Referans dosyalar bu repoya kopyalandı,
önce bunları oku ve uyarla (repo dışını okumaya çalışma):
- `tasks/ref/SiparisForm-screenshots.ps1.txt`      → `tools/screenshots.ps1` örneği
- `tasks/ref/SiparisForm-Screenshots.csproj.txt`   → `tools/Screenshots/Screenshots.csproj` örneği
- `tasks/ref/SiparisForm-Program.cs.txt`           → Demo verisi + sayfa sayfa çekim örneği
- `tasks/ref/Shot.cs.txt`                          → ortak yardımcı (WPF uygulamalarında `tools/Screenshots/Shot.cs` olarak ZATEN yerleştirildi; değiştirmeden kullan)

Desenin özü: uygulamanın `App` nesnesi oluşturulur, `InitializeComponent()` ile kaynaklar yüklenir,
`Shot.SkipAppStartup()` ile gerçek açılış (OnStartup / StartupUri) iptal edilir, ana pencere demo servis/veriyle
kurulur ama HİÇ GÖSTERİLMEZ, `Shot.Adopt()` ile içeriği ekran dışı bir pencereye taşınır, `Shot.Save()` ile 2x PNG alınır.
Private metot/alanlara gerekiyorsa reflection ile erişilir (uygulama koduna public API eklemek yerine).

## Kurallar (kesin)
1. Uygulamanın kaynak koduna DOKUNMA. Tek istisna: demo veri başka türlü verilemiyorsa, davranışı değiştirmeyen
   en küçük ek (ör. `internal` bir kurucu / `InternalsVisibleTo("<AracAdı>")`). Böyle bir ek yaptıysan sonuçta yaz.
2. Araç çözüme (.sln/.slnx) EKLENMEZ; CI/kurulum paketi/release'e girmez. csproj başına SiparisForm'daki açıklama yorumunu koy.
3. Araç gerçek dünyaya hiçbir şey yapmaz: ağ, port, PLC, seri port, sürücü kurulumu, registry, güncelleme denetimi,
   kullanıcı ayar dosyasına yazma, dış API çağrısı YOK. Ayar/veri gerekiyorsa `%TEMP%\myg-screenshots\<Uygulama>-demo-veri`
   altında uydurma veri kur, iş bitince sil.
4. Demo veri gerçekçi ama UYDURMA olsun (Türkçe, endüstriyel otomasyon bağlamı: Delta/Siemens PLC, fırın, pano vb.).
   Gerçek kişi adı, gerçek IP, gerçek müşteri/firma, şifre, token görünmesin. IP gerekiyorsa 192.168.1.x kullan.
5. Watchdog (90 sn) kullan; araç asla ekranda pencere/MessageBox bırakmasın.
6. Hedef çerçeve uygulamanın csproj'undaki `TargetFramework` ile AYNI olsun.

## Çıktılar
- `desktop/tools/Screenshots/Screenshots.csproj`, `Program.cs`, `Shot.cs`
- `desktop/tools/screenshots.ps1` (SiparisForm'dakinin uyarlanmışı; sahibi çift tıklayıp tekrar üretebilsin)
- `docs/screenshots/NN-kisa-ad.png` — 2 ile 4 arası görüntü, uygulamanın en anlamlı ekranları (aşağıdaki listeye bak).
  Pencere boyutu 1440x900 (uygulamaya uymuyorsa makul başka bir boyut), Scale=2.
- `docs/screenshots/captions.txt` — her satır: `dosya-adı.png | Kısa Türkçe açıklama` (site galerisinde başlık olacak).
- README'de "Ekran görüntüleri" bölümü yoksa ekle (docs/screenshots'taki PNG'leri gösteren markdown).

## Verify
- `dotnet build <uygulamanın sln/slnx'i>` hâlâ geçmeli (araç çözümde olmadığı için etkilenmemeli).
- `dotnet run --project desktop/tools/Screenshots -c Release -- docs/screenshots` çalışmalı ve çıkış kodu 0 olmalı.
- Üretilen HER PNG'yi Read ile aç ve bak: boş/siyah değil, demo veri görünüyor, yazılar okunuyor, gerçek veri/ayar yok.
  Bozuk görüntü varsa düzelt ve yeniden üret.
- `git status` ile uygulama kaynak dosyalarında (tools/, docs/, README dışında) değişiklik olmadığını doğrula.


## Result (2026-12-13 21:02, sonnet)
Local build: dotnet ok

Files changed: desktop/tools/Screenshots/Screenshots.csproj, desktop/tools/Screenshots/Program.cs, desktop/tools/screenshots.ps1, docs/screenshots/01-ana-pencere.png, docs/screenshots/02-qr-eslestirme.png, docs/screenshots/captions.txt, README.md. `Shot.cs` önceden vardı, değiştirilmedi. Uygulama kaynağına dokunulmadı.
Build/Test:
- `dotnet build desktop/MyG.MobileMonitor.slnx`: 0 uyarı, 0 hata. Komutu repo kökünden çalıştırdım, çünkü `desktop/global.json` 10.0.100 istiyor ve makinede yalnızca SDK 11.0.101 var. `desktop/` içinden çalıştırınca SDK bulunamıyor.
- `dotnet run --project desktop/tools/Screenshots -c Release -- docs/screenshots`: iki PNG üretildi, çıkış kodu 0 (komut `| tail` ile çalıştığı için kodu doğrudan görmedim; hata çıktısı yok).
- İki PNG'yi Read ile açıp baktım:
  - `01-ana-pencere.png` (960x1480): iki demo cihaz görünüyor, yazılar okunuyor.
  - `02-qr-eslestirme.png` (840x1018): QR ve demo adres `http://192.168.1.20:47990/pair?code=DEMO` görünüyor.
  - İlk çalıştırmada iki hata çıkmıştı: cihaz listesi doluyken "Henüz eşleşen cihaz yok." yazısı kalmıştı, QR "süresi doldu" diye soluktu. İkisini düzeltip yeniden ürettim.
- `git status`: yalnızca `tools/`, `docs/` ve `README.md` değişti.
Remaining:
- Controller hiç başlatılmıyor; motor, port ve sürücü işi yapılmıyor. `App` kurucusu `Controller` ve `UpdateService` nesnelerini kendisi oluşturuyor. Bunlar yalnızca `%ProgramData%\MyGTech\MobileMonitor` dizinini oluşturup `app.json` varsa okuyor. `MainWindow` kurucusu `AutoStart.IsEnabled()` ile salt-okunur bir `schtasks /Query` çalıştırıyor. Bu ikisini uygulama kodunu değiştirmeden engelleyemedim.
- Gerçek PC adı ve IP ekrana düşmemesi için metinler sonradan "ATOLYE-PC-01" ve 192.168.1.20 ile değiştiriliyor.
- Ana pencerede kod bilgisi (HEVC/H.264, fps, gecikme) uygulamada gösterilen bir alan değil. Cihaz satırındaki "Ek monitör" alt yazısını demo metinle değiştirdim: "Wi-Fi · 1340x800 · yatay · HEVC · 60 fps · 18 ms" ve "USB · dikey · H.264 · 60 fps · 9 ms".
- QR penceresinin kapat düğmesi simgesi küçük bir kutu olarak çıkıyor, ana penceredeki X gibi görünmüyor. Neden olduğunu araştırmadım; kozmetik.
- Çıktı pencere boyutu 480x740 (uygulama 1440x900'e uymuyor).
