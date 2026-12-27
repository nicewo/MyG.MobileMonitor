model: opus
max_turns: 80
# T99 Tablette kenar oku ve kısayol şeridi

T97 ve T98 bitmiş olmalı; yoksa BLOCKED yaz.

## Oku
`Game.java` (`floatingMenuButton`, `initFloatingButton`, dokunma aktarımı), `GameMenu.java`, `deck/ModeLink.java`, `activity_game.xml`, `docs/MYG-MOBILEMONITOR-UI-DESIGN.md`.

## Ok
- Yayın ekranında, varsayılan sol üstte küçük bir genişletme oku (yaklaşık 22x44 dp, dokunma alanı 48 dp). Dururken yaklaşık %35 opak.
- Basılı tutup sürükleyince yer değiştirir, bırakınca en yakın sol ya da sağ kenara yapışır; yeri dikey ve yatay kullanım için ayrı saklanır. Kısa dokunuş şeridi açar. Dokunuşlar PC'ye gitmemeli.
- Mevcut yüzen düğmenin yerini alır; eski ayar açık olanlarda da ok gelir. Ayarlar'da gösterme anahtarı kalır, varsayılan AÇIK. Geri tuşu menüsü çalışmaya devam eder.

## Şerit
Oyun hızlandırıcı panelleri gibi: okun bulunduğu kenardan kayan, saydam koyu, tek sütun, simge + kısa yazı. Dışına dokununca ya da 6 sn dokunulmayınca kapanır. Yayını durdurmaz, odağı bozmaz. MyG paleti, en az 48 dp hedefler; sığmazsa kaydırılır.
1. **Genişlet / Yinele** iki parçalı anahtar. Birden çok PC ekranı varsa uzun basınca hangi ekranın yineleneceği seçilir.
2. **Ses:** PC / Tablet / İkisi. Yalnız `audioModes` içindekiler. Altında tablet ses düzeyi kaydırıcısı.
3. Klavye, 4. Fare / dokunma modu, 5. Yakınlaştırma, 6. Win tuşu, 7. Alt+Tab, 8. Kopyala / Yapıştır, 9. Şarj göstergesi, 10. Deck'e geç, 11. Tüm menü, 12. Bağlantıyı kes (onaylı).
- Durum yalnız PC'den gelen `session.state` ile değişir; istek sürerken küçük ilerleme göster, 5 sn içinde yanıt yoksa kısa hata yaz. PC eski sürümse 1 ve 2 görünmez.
- "PC" ses modunda tablet kendi çıkışını kısar; ses akışını yeniden bağlamaz. Mod değişince ya da yayın bitince tabletin sistem ses düzeyi değişmemiş olmalı.
- Yinele'ye geçince ekranda bir kez kısa "PC ana ekranı", dönünce "Ek ekran" yazısı.
- Kopup yeniden bağlanınca son ekran ve ses seçimi PC'den gelen durumla yeniden gösterilir.
- Saf sınıflara ayır ve JUnit yaz: ok konumu ve kenara yapışma, hangi düğmelerin görüneceği, istek/yanıt durumu. API 21 korumaları.

Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır; Android testlerini koşmaz, bunu sonuca yaz). Cihazda görülmeyen "donanimda dogrulanmadi".
