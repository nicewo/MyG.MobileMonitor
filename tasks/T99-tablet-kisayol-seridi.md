model: opus
max_turns: 80
# T99 Tablette kenar tutamağı ve kısayol şeridi

T97 ve T98 bitmiş olmalı; yoksa BLOCKED yaz.

## Oku
`Game.java` (`floatingMenuButton`, `initFloatingButton`, dokunma aktarımı), `GameMenu.java`, `deck/ModeLink.java`, `activity_game.xml`, `docs/MYG-MOBILEMONITOR-UI-DESIGN.md`.

## Tutamak (kullanıcının gösterdiği örnek: Tecno/HiOS yan paneli)
- Yayın ekranında kenara YAPIŞIK, ince, gri, dikey bir çizgi: yaklaşık 5 dp geniş, 56 dp yüksek, yalnız iç köşeleri yuvarlak, yaklaşık %45 opak gri. Ok, simge ya da yazı yok. Görünen kısım ince kalır, dokunma alanı 24 x 72 dp.
- Varsayılan yer sol kenar, üstten yaklaşık %15-25. Dokununca ya da içeri doğru kaydırınca şerit açılır. Basılı tutup sürükleyince kenar boyunca ya da karşı kenara taşınır (tutunca hafif büyür ve titreşir), bırakınca kenara yapışır; yeri dikey ve yatay kullanım için ayrı saklanır.
- Tutamağa dokunuş PC'ye gitmez; dokunma alanı dışındaki kenar dokunuşları normal gider. Sistem geri hareketiyle çakışmasın diye yalnız tutamak alanı için `setSystemGestureExclusionRects` (API 29+).
- Kullanıcının telefonunda sistemin kendi paneli de sol üstte duruyor; bu yüzden taşınabilmesi şart.
- Mevcut yüzen düğmenin yerini alır; eski ayar açık olanlarda da tutamak gelir. Ayarlar'da gösterme anahtarı, varsayılan AÇIK. Geri tuşu menüsü çalışmaya devam eder.

## Şerit
- Kenardan kısa kaymayla (150-180 ms) gelen YÜZEN panel: kenardan yaklaşık 12 dp içeride, yaklaşık 84 dp geniş, köşeleri 24 dp yuvarlak, koyu gri yarı saydam (%90), ince açık kenarlık. Ekran yüksekliğinin en çok %88'i.
- Tek sütun: 48 dp yuvarlatılmış kare simge, altında kısa yazı (en çok 2 satır, 11-12 sp). İçerik sığmazsa kaydırılır; üst ve alt uçta yumuşak solma.
- En altta sabit, hap biçimli "tümü" düğmesi (dört kare simgesi): tüm menüyü açar.
- Açıkken arkadaki yayın sürer ve görünür. Dışına dokununca kapanır ve o dokunuş PC'ye gitmez; 6 sn dokunulmayınca da kapanır. Odağı bozmaz. MyG paleti: etkin öğe mavi.
- Aynı bileşen Deck ekranında da kullanılabilsin diye bağımsız bir görünüm sınıfı olsun; bu görevde yalnız yayın ekranına takılır.

Öğeler (yukarıdan aşağı):
1. **Genişlet / Yinele** iki parçalı anahtar. Birden çok PC ekranı varsa uzun basınca hangi ekranın yineleneceği seçilir.
2. **Ses:** PC / Tablet / İkisi. Yalnız `audioModes` içindekiler. Altında tablet ses düzeyi kaydırıcısı.
3. Klavye, 4. Fare / dokunma modu, 5. Yakınlaştırma, 6. Win tuşu, 7. Alt+Tab, 8. Kopyala / Yapıştır, 9. Şarj göstergesi, 10. Deck'e geç, 11. Bağlantıyı kes (onaylı).
- Durum yalnız PC'den gelen `session.state` ile değişir; istek sürerken küçük ilerleme göster, 5 sn içinde yanıt yoksa kısa hata yaz. PC eski sürümse 1 ve 2 görünmez.
- "PC" ses modunda tablet kendi çıkışını kısar; ses akışını yeniden bağlamaz. Mod değişince ya da yayın bitince tabletin sistem ses düzeyi değişmemiş olmalı.
- Yinele'ye geçince ekranda bir kez kısa "PC ana ekranı", dönünce "Ek ekran" yazısı.
- Kopup yeniden bağlanınca son ekran ve ses seçimi PC'den gelen durumla yeniden gösterilir.
- Saf sınıflara ayır ve JUnit yaz: tutamak konumu ve kenara yapışma, hangi düğmelerin görüneceği, istek/yanıt durumu. API 21 korumaları.

Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır; Android testlerini koşmaz, bunu sonuca yaz). Cihazda görülmeyen "donanimda dogrulanmadi".
