model: opus
max_turns: 70
# T104 Deck tam ekran: gizlenen üst çubuk

T103 bitmiş olmalı; yoksa BLOCKED yaz. Kullanıcı üst satırın (PC adı, sayfa sekmeleri, Düzenle, Bağlı, Monitöre geç) sürekli yer kaplamasını istemiyor; Deck karoları bütün ekranı kullansın.

## Oku
`deck/DeckActivity.java` (başlık, sekmeler, kaydırarak sayfa geçişi, düzenleme modu, karartma), `DeckGridLayout.java`, Deck layout dosyaları, `docs/MYG-MOBILEMONITOR-UI-DESIGN.md`.

## Düzen
- Karo ızgarası HER ZAMAN tam yüksekliği kullanır. Çubuk açılınca karoların ÜSTÜNE biner; ızgara yeniden boyutlanmaz, karolar yer değiştirmez.
- Çubuk gizliyken üst ortada yalnız ince bir gösterge: sayfa sayısı kadar küçük nokta, etkin sayfa mavi ve uzun. En çok 10 dp yer kaplar. Yarı saydam, dikkat çekmez.
- Sağ ve sol boşluk eşit görünsün: kamera çentiği yoksa gereksiz kenar boşluğu bırakma; varsa yalnız çentik kadar.
- Sistem durum ve gezinme çubukları Deck'te gizli (kenardan çekince geçici görünür).

## Üst çubuğun açılması
- Üst kenardaki göstergeye dokununca (dokunma alanı en az 48 dp geniş, 24 dp yüksek) ya da üst kenardan aşağı çekince 160 ms'de iner. Altındaki karoya yanlışlıkla basılmamalı.
- 4 sn dokunulmayınca, bir sayfa seçilince (1 sn sonra) ya da çubuğun dışına dokununca yukarı kayar. Dışına yapılan bu ilk dokunuş karoyu ÇALIŞTIRMAZ. Ekran karartmasından uyanma dokunuşuyla karışmasın.
- İçerik: solda PC adı ve bağlantı noktası, ortada sayfa sekmeleri (sığmazsa kaydırılır), sağda tek simge.
- Deck ilk açılışta çubuğu 3 sn gösterir, sonra gizler. İlk üç açılışta göstergenin altında kısa ipucu: "Menü için buraya dokun".

## Sağ üstteki simge (dişli)
Çubuğun içindedir, dokununca küçük menü açılır: **Deck'i düzenle**, **Monitöre geç**, **Programa göre sayfa: Kapalı / Öner / Otomatik** (T103), **Üst çubuk: Gizle / Sabit**, **Deck'ten çık**. Yetkisi olmayan öğe görünmez. Eski "Düzenle" ve "Monitöre geç" düğmeleri kalkar.

## Gizliyken kaybolmaması gerekenler
- Bağlantı koparsa ya da yeniden bağlanıyorsa üst ortada küçük kırmızı/turuncu bir rozet kendiliğinden görünür, bağlanınca kalkar. Bağlıyken hiçbir şey yazmaz.
- T103'teki "Öner" düğmesi çubuk gizliyken göstergenin yanında küçük bir rozet olarak çıkar, karoların okunmasını engellemez.
- Düzenleme modunda çubuk sabit kalır; "Bitti" ve "Vazgeç" düğmeleri görünür.
- Geri tuşu: çubuk ya da menü açıksa önce onu kapatır.
- Kaydırarak sayfa geçişi, kaydırıcılar ve pano/uygulama sesleri listeleri bozulmamalı.

"Sabit" seçilirse çubuk ızgarayı küçülterek eskisi gibi durur (daha alçak, en çok 44 dp). Varsayılan Gizle.

Görünürlük zamanlaması ve dokunma kararı saf sınıfta, JUnit testli. Dikey ve yatay, telefon ve tablet için çalışmalı.
Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır; Android testlerini koşmaz, sonuca yaz). Cihazda görülmeyen "donanimda dogrulanmadi".
