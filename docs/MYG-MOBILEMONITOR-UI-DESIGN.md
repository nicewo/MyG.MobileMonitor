# MYG MobileMonitor — UI/UX Tasarım Rehberi

Bu belge Windows WPF ve Android uygulamalarında ortak görsel dili tanımlar. Hedef, mevcut uygulamanın teknik/streaming altyapısını değiştirmeden ürün deneyimini tek bir MYG MobileMonitor kontrol merkezine dönüştürmektir.

## Marka ve görsel yön

- Ana zemin: koyu antrasit.
- Ana vurgu: elektrik mavisi.
- İkincil vurgu: bordo; küçük alanlarda, seçili olmayan ikincil aksiyonlarda veya dekoratif çizgide.
- Metin: açık gümüş/beyaz.
- Başarı: yeşil; uyarı: turuncu; hata: kırmızı.
- Genel his: endüstriyel, teknik, modern, profesyonel; oyun arayüzü gibi neon ve yoğun efektli değil.

## Tasarım token'ları

| Token | Değer |
|---|---|
| `myg_bg` | `#15181C` |
| `myg_surface` | `#1F242B` |
| `myg_surface_elevated` | `#252C35` |
| `myg_border` | `#2C333C` |
| `myg_text` | `#E8ECF1` |
| `myg_subtext` | `#8B96A3` |
| `myg_blue` | `#2E9BFF` |
| `myg_blue_pressed` | `#1F7FDB` |
| `myg_burgundy` | `#7D2942` |
| `myg_green` | `#22C55E` |
| `myg_red` | `#E5484D` |
| `myg_orange` | `#FF8A1F` |

Windows `App.xaml` ve Android `res/values/colors.xml` aynı token değerlerini korumalıdır. Token isimleri platforma göre uygun casing ile yazılabilir.

## Tipografi ve boşluk

- Windows: Segoe UI Variable / Segoe UI.
- Android: platformun okunaklı sans-serif ailesi; ağırlık ve ölçüler tutarlı.
- Ana ekran başlığı: 22–26sp/dip.
- Bölüm başlığı: 16–18.
- Kart başlığı: 14–16, semibold.
- İkincil metin: 12–14.
- Ana aksiyon butonu en az 44dp/dip yüksekliğinde.
- Android dokunma hedefi en az 48dp.
- Kart köşeleri 10–14dp/dip; kart içi boşluk 14–18.
- Kenarlık ince ve düşük kontrastlı; her kartı kalın çizgiyle çerçevelemeyin.

## Bileşen dili

### Kart
Düz yüzey, ince border, sınırlı radius. Gereksiz gradient/blur kullanmayın. Hover/pressed durumları kısa ve hafif olmalı.

### Birincil buton
Elektrik mavisi dolgu, beyaz metin, semibold. Tek ekranda birincil aksiyon hiyerarşisi net olmalı.

### İkincil buton
Yükseltilmiş yüzey, ince border, açık metin. Destructive aksiyonlar kırmızı metin/ikonla gösterilmeli.

### Durum rozeti
Metin ve ikonla birlikte renk:
- Keşfedildi: nötr/gri.
- Eşleşti: mavi.
- Bağlanıyor: turuncu.
- Monitor aktif: yeşil.
- Deck aktif: elektrik mavisi.
- Çevrimdışı: gri.
- Dikkat gerekli: kırmızı/turuncu.

Renk tek başına anlam taşımamalı.

## Windows ana pencere

Önerilen ana navigasyon: Genel Bakış, Cihazlar, Deck, Ayarlar. Mevcut sürümde tek pencere/tek sayfa bulunuyorsa navigation aşamalı eklenmeli; var olan event handler'lar ve isimli kontroller korunmalı.

### Genel Bakış
- Üstte MYG MobileMonitor başlığı, sürüm ve genel uygulama durumu.
- Özet kartları: eşleşmiş cihazlar, aktif Monitor oturumları, aktif Deck oturumları.
- Ana aksiyon: paylaşımı başlat/durdur (mevcut Monitor host işlemi).
- Son cihazlar ve uyarılar.

### Cihazlar
Cihaz kartı:
- Sol: cihaz tipi ikonu, cihaz adı, alt satırda bağlantı ve son görülme.
- Sağ: durum rozeti ve taşma menüsü.
- Alt aksiyonlar: Monitor ve Deck mod seçimi.
- Profil ayarları: “Bu cihaz bulunduğunda otomatik başlat”, “Bağlantı kesilirse yeniden dene”, bağlantı türü.
- Eşleşmemiş cihazda yalnızca keşif bilgisi ve “Eşleştir”; otomatik başlatma kapalı/erişilemez.
- Eşleşmiş fakat aktif olmayan cihaz ile aktif oturum görsel olarak ayırt edilmeli.

### Deck
- Üstte seçili PC/cihaz ve bağlantı durumu.
- Widget alanı grid tabanlı.
- İlk etapta statik grid ve canlı telemetri kartları; editör/drag-drop sonraki faz.
- Widget'lar boş veri, veri yok, bağlantı koptu ve normal durumlarını ayırt etmeli.

### Ayarlar
- Genel, bağlantı, güvenlik, Deck, görünüm ve hakkında bölümleri.
- Tehlikeli işlemler (eşleşmeyi kaldır, tüm cihaz izinlerini iptal et) ayrı ve açıklamalı onay ister.

## Android ana uygulama

Android ana ekranı mevcut streaming ekranından ayrılmalıdır. `PcView` ve stream activity görevleri birbirine karıştırılmamalı; stream başlatma/renderer/input akışı korunmalıdır.

### Navigation
- Telefon: alt gezinme (Genel Bakış, Cihazlar, Deck, Ayarlar).
- Tablet: sol navigation rail + geniş içerik.
- Landscape: iki kolonlu cihaz/özet görünümü.
- Ekran yoğunluğu pencere boyutuna göre responsive olmalı.

### Genel Bakış
- PC bağlantı durumu.
- Aktif cihazlar ve modları.
- Hızlı Monitor/Deck erişimi.
- Bağlantı yoksa boş durum, yönlendirici açıklama ve PC ekleme.

### Cihaz kartları
- Cihaz adı, türü ve durum rozeti.
- Wi-Fi/USB simgesi.
- Monitor/Deck seçim kontrolü.
- Profil ayarlarına giden detay sayfası.
- Otomatik başlatma anahtarı yalnızca paired ve doğrulanmış cihazda.

### Deck
- Karolar tüm ekranı kullanır; sistem çubukları gizli. Kenar boşluğu 8 dp, çentik varsa çentik kadar.
- Üst çubuk (44 dp, `myg_card`) gizlidir ve karoların üstüne 160 ms'de iner; ızgara yer değiştirmez. Solda PC adı ve bağlantı, ortada sekmeler, sağda dişli menüsü. Göstergeye dokununca ya da üst kenardan çekince açılır; 4 sn dokunulmayınca, sayfa seçilince (1 sn) ya da dışına dokununca kapanır. Dışına ilk dokunuş karoyu çalıştırmaz. Karar `DeckBar` sınıfındadır.
- Gösterge: üst ortada sayfa noktaları (4 dp, etkin sayfa mavi 14 dp), üst 10 dp içinde; dokunma alanı en az 72 x 24 dp.
- Göstergenin solunda yalnız bağlantı yokken turuncu/kırmızı rozet, sağında program sayfası önerisi. Hatalar altında 5 sn görünür.
- "Üst çubuk: Sabit" seçiliyken ve düzenlerken çubuk ızgarayı küçültüp kalır.
- Widget kartları responsive grid.
- Sayısal metrikler büyük ve okunaklı; birimler küçük.
- Grafikler sade, grid çizgileri düşük kontrastlı ve legend açık.

### Yayın ekranı: kenar tutamağı ve kısayol şeridi
- Tutamak: kenara yapışık gri çizgi (5 x 56 dp, %45 opak), dokunma alanı 24 x 72 dp. Dokunma ya da içeri kaydırma açar; basılı tutunca taşınır, yeri dikey ve yatay için ayrı saklanır.
- Şerit (`QuickStripView`): kenardan 12 dp içeride, 84 dp geniş, 24 dp köşe, `myg_card` %90, yüksekliğin en çok %88'i. Dışına dokununca ya da 6 sn sonra kapanır, odak almaz. Yayına bağlı değildir; Deck'te de kullanılabilir.
- Ekran ve ses seçimi yalnız PC'nin `session.state` mesajıyla değişir; istek sürerken ilgili düğmede ilerleme gösterilir.
- Tablet sesi kaydırıcısı ve "PC" ses modu yalnız uygulamanın kendi çıkışını kısar. Sistem ses düzeyine dokunulmaz; kaydırıcı her yayında %100'den başlar.
- Ağ değişirken ekran kapanmaz: son kare %60 siyahla karartılır, ortada tek satır yazı ("Wi-Fi'ye geçiliyor", "Kabloya geçiliyor", "Yeniden bağlanılıyor"). 30 sn sonra hata penceresi "Yeniden bağlan" düğmesiyle açılır.

### Ayarlar
- Bağlantı, güvenlik, görünüm, telemetri ve uygulama bilgisi.
- Cihaz kaldırma/sertifika iptali net onay diyaloğu ile yapılmalı.

## Etkileşim ve hareket

- Geçişler 120–180ms aralığında ve yalnızca yönlendirme/expanded state için.
- Sürekli pulse/glow/animasyon yok.
- Bağlanıyor durumu küçük progress göstergesiyle anlatılır.
- Başarılı bağlantı, yalnızca backend onayından sonra gösterilir.
- Toggle kontrolleri kaydedilen gerçek profil state'ini göstermeli; sahte UI state kullanılmamalı.
- Ağ/USB keşfi sırasında ekranı bloklayan ana thread işlemi yapılmamalı.

## Tasarım uygulama sırası

1. Ortak renk token'larını tamamla.
2. WPF ana pencere ve cihaz kartı hiyerarşisini düzenle.
3. Android ana Activity için MobileMonitor ana ekranını oluştur; mevcut stream Activity'yi koru.
4. Cihaz listesi ve profil detayını ekle.
5. Deck ana sayfa ve widget kartlarını ekle.
6. Telefon/tablet responsive davranışlarını ve erişilebilirliği doğrula.

## Tasarımın kapsam dışı bıraktıkları

- Backend davranışını UI event handler içine gömmek.
- Monitor streaming pipeline'ını yeniden yazmak.
- Artemis/Moonlight düşük seviye stream/input kodunu değiştirmek.
- Kullanıcı onayı olmadan pairing, izin veya oturum başlatmak.
- Tasarım demosunda gerçek olmayan telemetriyi gerçek sistem verisi gibi göstermek.


## Repository'de uygulanan görsel değişiklikler

Bu tasarım rehberinin ilk uygulama turunda aşağıdaki mevcut ekranlar doğrudan yenilenmiştir:

- `desktop/MyG.MobileMonitor/MainWindow.xaml`: ana pencere geniş masaüstü kontrol merkezi düzenine alındı; özel başlık alanı, PC paylaşım kartı, QR/PIN eşleştirme paneli, uygulama tercihleri ve cihaz listesi aynı görsel sistemde toplandı. Mevcut code-behind tarafından kullanılan kontrol adları ve event handler bağlantıları korundu.
- `desktop/MyG.MobileMonitor/App.xaml`: WPF tema token'ları ortak MYG renk paletine göre düzenlendi.
- `android/app/src/main/res/layout/activity_pc_view.xml`: Android ana ekran başlığı, bağlantı tanıtım kartı, cihaz keşif başlığı ve boş/yükleniyor durumu yeniden tasarlandı.
- `android/app/src/main/res/layout/pc_grid_item.xml`: PC keşif kartları yatay, daha kompakt ve durum bilgisini öne çıkaran tasarıma alındı.
- `android/app/src/main/res/layout/pc_grid_view.xml`: responsive cihaz grid aralıkları düzenlendi.
- `android/app/src/main/res/values/colors.xml`: Android renk token'ları WPF ile eşitlendi.

Bu UI turu görsel katmanı yeniler; henüz Deck backend'i, cihaz profili, mod değiştirme, auto-start veya telemetri davranışı eklemez. Bu kontroller backend sözleşmeleri netleştiğinde aynı tasarım sistemi üzerinde gerçek durumla bağlanmalıdır. Mevcut Android PC kartına dokunma davranışı ve Windows code-behind event isimleri korunmuştur.
