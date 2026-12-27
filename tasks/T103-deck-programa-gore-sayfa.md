model: sonnet
max_turns: 45
# T103 Deck: programa göre sayfa değişimi rahatsız etmesin

Kullanıcı hızlı çalışırken PC'de öndeki program değiştikçe Deck sayfasının kendiliğinden değişmesini çok rahatsız edici buluyor; uzun süre tek programda çalışırken işe yarayabileceğini düşünüyor.

## Yapılacak
Tabletteki mevcut açık/kapalı ayar üç seçeneğe döner: **Kapalı / Öner / Otomatik**. Varsayılan **Öner**. Eski ayar kapalıysa Kapalı kalır; açıksa Öner'e geçer.
- **Öner:** sayfa ASLA kendiliğinden değişmez. Öndeki programın sayfası varsa sayfa göstergesinin yanında küçük bir düğme belirir (örneğin "ISPSoft ›"); dokununca o sayfaya gider. Yerleşimi kaydırmaz, başka karonun üstüne binmez, program değişince sessizce güncellenir ya da kalkar.
- **Otomatik:** program en az 8 sn kesintisiz önde kalınca geçer. Son dokunuştan sonra 15 sn, parmak ekrandayken, düzenleme modunda ya da açık pencere varken geçmez. Sayfayı kullanıcı elle değiştirdiyse, öndeki program değişene kadar elle seçime dokunmaz. Programdan çıkınca önceki sayfaya da aynı 8 sn kuralıyla döner.
- Kısa süreli pencereler (Alt+Tab, başlat menüsü, bildirim, masaüstü) program değişikliği sayılmaz.
- Seçenek Deck ekranındaki menüden de değiştirilebilsin.

Karar mantığı saf sınıfta, JUnit testli. PC protokolü (`page.focus`) değişmez.
Bitti sayılır: `build.ps1` 0 ile çıkar (runner çalıştırır; Android testlerini koşmaz, sonuca yaz).
