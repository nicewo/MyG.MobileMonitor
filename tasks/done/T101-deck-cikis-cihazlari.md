model: opus
max_turns: 70
# T101 Deck: çıkış cihazı listesi ve gelişmiş uygulama sesleri

T98 bitmiş olmalı; yoksa BLOCKED yaz. "Uygulama sesleri" (`mixer`) widget'ı ZATEN VAR; yeniden yazma, geliştir.

## Oku
`Deck/Commands/AudioMixer.cs`, `AudioEndpoint.cs`, `DeckCommandExecutor.cs`, `Deck/Telemetry/DesktopSources.cs`, `TelemetryCollector.cs`, `DeckProfileModels.cs`, `DeckTemplates.cs`, `DeckEditorWindow.cs`; android `deck/DeckMixerView.java`, `DeckActivity.java`, `DeckTelemetry.java`, `DeckCatalog.java`; belge 7.2-7.3.

## 1. Çıkış cihazları (`outputs` widget'ı, adı "Ses çıkışı")
- PC'deki etkin hoparlör/kulaklık/HDMI/Bluetooth çıkışları alt alta sıralanır: ad, tür simgesi, seçili olan mavi ve işaretli. Dokununca Windows varsayılan çıkışı ona geçer (multimedya ve iletişim rolleri birlikte; motorun kullandığı `IPolicyConfig` yolu). Çalan ses kesilmeden yeni cihaza geçmeli.
- Liste kısa ve okunur olsun: devre dışı ve takılı olmayanlar görünmez; "Hoparlör (Realtek(R) Audio)" gibi adlar sadeleşir, aynı ad iki kez varsa ayırt edilir. Kullanıcı PC'deki Deck düzenleyicisinden cihaz gizleyebilir (sanal gürültü önleme aygıtları gibi).
- Cihaz takılıp çıkınca ya da Windows'tan değişince liste 1-2 sn içinde güncellenir. Seçilen cihaz kaybolduysa hata yazısı, sessizlik değil.
- Listenin sonunda "Tablet" satırı için yer: T98'in `audioModes` bilgisi tablet diyorsa ve bu cihaz yayın alıyorsa gösterilir ve T98 yolunu kullanır. Deck'teyken tablet sesi T102'de gelecek; bu görevde Deck'te gösterme.
- Komutlar mevcut Deck izinlerine tabi (`CanControlPc`). Cihaz kimliği doğrulanır: yalnız o an listelenen kimlik kabul edilir.

## 2. Uygulama sesleri
- Bugün yalnız VARSAYILAN çıkışın oturumları listeleniyor. Tüm etkin çıkışlardaki uygulamalar listelensin; aynı uygulama tek satır.
- Her satır: simge ya da baş harf, ad, kaydırıcı, sustur düğmesi, yüzde. O an ses çıkaran uygulamalar üstte ve küçük bir ses göstergesiyle; sıra parmak kaydırıcıdayken değişmesin.
- Uygulama adı birkaç saniye sustu diye satır hemen kaybolmasın (30 sn).
- Çok uygulama varsa liste kaydırılır; kaydırma ile ses kaydırıcısı karışmamalı.
- Satıra uzun basınca "yalnız bunu duy": diğerleri susar, tekrar basınca önceki durumlar aynen döner. Deck kapanır ya da bağlantı koparsa da eski durum geri gelir.

## 3. Yerleşim
- Yeni kurulumda ve değiştirilmemiş hazır panelde ses sayfası: üstte ana ses düzeyi, altında "Ses çıkışı" ve "Uygulama sesleri". Kullanıcının düzenlediği profil DEĞİŞMEZ (`DeckTemplates.Previous` düzeni), ona yalnız widget seçicide yeni karo gelir.
- Eski APK bilinmeyen widget türünde çökmemeli; koddan doğrula.

Testler: komut doğrulama, ad sadeleştirme, sıralama, "yalnız bunu duy" geri alma, şablon geçişi. Android'de saf sınıflar için JUnit.
Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır; Android testlerini koşmaz, sonuca yaz).


## Result (2026-12-28 07:09, opus)
Local build: build.ps1 ok

- **Bu oturumda, belge:** `docs/MYG-MOBILEMONITOR-BACKEND-PLAN.md` 7.3
- **Önceden yapılmış, korunan masaüstü işi:**
  - Ses: `AudioMixer`, `AudioSessions`, `DeckCommandExecutor`, `IAudioDevices`, `WindowsAudioDevices`
  - Deck: `DeckConnection`, `DeckService`, `DeckTemplates`, `DeckProfileModels`, `DeckEditorWindow`
  - Diğer: telemetri kaynakları, `Controller`, `MainWindow`, `AudioSwitchTests`, `DeckActionTests`, `TelemetryTests`
Build/Test:
- `dotnet build desktop/MyG.MobileMonitor.Tests/MyG.MobileMonitor.Tests.csproj`: başarılı, 0 hata (1 WFO0003 uyarısı)
- `dotnet test` (kök klasörden): SDK'nın VSTest hatasıyla durdu, hiçbir test koşmadı
- Test exe'si, `build.ps1` ve gradle: not run (izin yok)
Remaining:
- `build.ps1` Android'i yalnız derler. `DeckAudioListsTest` ve `DeckScreensTest` ayrıca koşulmalı.
- donanimda dogrulanmadi: çalan sesin kesilmeden yeni çıkışa geçmesi, cihaz takıp çıkarınca 1-2 sn'de güncelleme, "yalnız bunu duy" geri alma, tablette kaydırma ve uzun basma.
- Eski APK bilinmeyen türde çökmüyor: koddan bakıldı, tür adını yazan boş bir karo çiziyor.
- "Tablet" satırı Deck'te bilerek yok (T102); yeri için kod eklenmedi.
- Ses göstergesi saniyede bir güncellenir (telemetri aralığı).
