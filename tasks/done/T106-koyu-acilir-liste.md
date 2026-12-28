---
model: sonnet
max_turns: 20
---
# Açılır listeler koyu temada okunmuyor

Amaç: Cihaz ayarındaki "Deck profili" listesinde yazı beyaz, zemin beyaz; hiçbir şey görünmüyor. Sebep: `App.xaml` satır 20'deki genel `TextBlock` stili yazıyı açık renk yapıyor, `ComboBox` ise Windows'un açık renk şablonunu kullanıyor.

## Dosyalar (hepsi desktop/MyG.MobileMonitor/)
- `App.xaml`: renkler satır 7-18, stiller satır 20-80. Değişecek.
- `MainWindow.xaml` satır 149-151: `TabletAudioBox`. Değişecek.
- `DeviceDetailWindow.cs` satır 54-62 ve `DeckEditorWindow.cs` satır 580: yalnız bak; yerel Foreground/Background stili eziyorsa kaldır.

## Yapılacak
- `App.xaml`'e anahtarsız (genel) `ComboBox` ve `ComboBoxItem` stili, kendi `ControlTemplate`'i ile. Kutu ve açılan liste zemini `SurfaceElevated`, kenar `CardBorder`, yazı `Text`, ok `SubText`, köşeler `Input` stiliyle uyumlu.
- Üzerine gelinen/klavyeyle gezilen satır `CardBorder` zemin; seçili satır `Blue` zemin, beyaz yazı. Devre dışı: yazı `SubText`. Klavye odağında kenar `Blue`.
- Liste en az kutu genişliğinde, en çok 320 yükseklik, kaydırılabilir. `PART_Popup` adı ve klavye kullanımı korunur. `ItemTemplate` ve düz metin öğelerin ikisi de görünür.
- `MainWindow.xaml` satır 150'deki `Foreground="Black"` kaldırılır.
- Başka ekran veya davranış değişmez, paket eklenmez.

## Kabul
- Üç listede de kapalı kutu, açık liste ve seçili satır koyu zeminde açık yazıyla okunur.
- Gerçek pencerede bakılmadıysa sonuca "gözle doğrulanmadı" yaz.

## Verify
`dotnet build desktop/MyG.MobileMonitor.slnx -v q -nologo`


## Result (2026-12-29 02:12, sonnet)
Local build: build.ps1 ok

Açılır listeler için `App.xaml` dosyasına koyu temalı genel `ComboBox` ve `ComboBoxItem` şablonu ekledim; derleme başarılı. Gerçek pencerede açıp bakmadım, yani **gözle doğrulanmadı**.
STATUS: SUCCESS
Files changed: desktop/MyG.MobileMonitor/App.xaml, desktop/MyG.MobileMonitor/MainWindow.xaml
Build/Test: `dotnet build desktop/MyG.MobileMonitor.slnx -v q -nologo` → başarılı, 0 hata, 1 uyarı (WFO0003, yüksek DPI manifest ayarı)
Remaining: Üç listede kapalı kutu, açık liste, seçili satır ve klavye kullanımı gözle doğrulanmadı.
