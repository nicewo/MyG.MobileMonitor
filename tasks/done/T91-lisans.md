---
model: sonnet
max_turns: 25
---
# Lisans ve üçüncü taraf bildirimleri

Amaç: repoda ve kurulan uygulamada lisans durumu açık ve tutarlı olsun.
- Mevcut GPL lisans dosyası DEĞİŞMEZ. README "Lisans" bölümü GPL ile tutarlı mı bak.
- Bu repo Moonlight/Artemis ve Apollo türevidir: yukarı akış projelerinin adı, bağlantısı, lisansı ve değiştirildikleri bilgisi README + `THIRD-PARTY-NOTICES.md` içinde açık yazsın. `host/LICENSE`, `host/NOTICE` ve kaynak başlıklarına dokunma. android/ ve host/ koduna dokunma.
- `THIRD-PARTY-NOTICES.md`: kurulumla dağıtılan paketlerin adı, sürümü, lisansı, bağlantısı. Dosya varsa yalnız eksikleri tamamla. Sürümleri `Directory.Packages.props` / `.csproj` dosyalarından al; test paketleri yazılmaz.
- Bilinen lisanslar (bunları kullan, araştırma yapma): .NET Runtime / WPF / System.* / Microsoft.Data.Sqlite / DocumentFormat.OpenXml / CommunityToolkit.Mvvm / Velopack / QRCoder / PDFsharp-MigraDoc / ClosedXML = MIT; HidSharp / PdfPig / ZXing.Net / Serilog / SQLitePCLRaw = Apache-2.0; SQLite = public domain; Dirkster.AvalonDock = Ms-PL. Listede olmayan bir paketin lisansını UYDURMA: tabloya "doğrulanmadı" yaz ve Remaining'de bildir.
- Lisans dosyası ve `THIRD-PARTY-NOTICES.md` ana uygulama projesinin publish çıktısına kopyalansın (`<None Include=... CopyToPublishDirectory="PreserveNewest" Link=... />`).
- Uygulamada Hakkında penceresi veya sürüm yazan bir ayar alanı varsa oraya tek satır lisans bilgisi ekle; yoksa yeni ekran yapma.

## Ortak kurallar
- Arayüz metinleri Türkçe; mevcut stil kullanılır. Yeni NuGet paketi eklenmez.
- Telif satırı: `© 2026 Muhammed Yusuf Gültekin (MYG TECH)`. Üçüncü taraf telif/lisans bildirimleri silinmez, değiştirilmez.
- Hiçbir belgede veya commit metninde Claude/Anthropic adı geçmez.

## Verify
`git diff --stat` ile değişiklikleri gözden geçir; derlemeyi runner/CI yapar.


## Result (2026-12-24 22:58, sonnet)
Local build: dotnet ok

STATUS: SUCCESS
Files changed: THIRD-PARTY-NOTICES.md (yeni), README.md, desktop/MyG.MobileMonitor/MyG.MobileMonitor.csproj, desktop/MyG.MobileMonitor/MainWindow.xaml
Build/Test: `git diff --stat` çalıştırıldı. Derleme çalıştırılmadı, runner yapacak.
Remaining:
- README "Lisans" bölümü zaten GPL-3.0 ve Artemis/Apollo kökenini söylüyordu. Üçüncü taraf bildirimlerine bağlantı ile telif satırını ekledim.
- Hakkında penceresi yok. Ana penceredeki sürüm yazısına (`VersionRun`) tek satırlık lisans ipucu (ToolTip) koydum, yeni ekran yapmadım.
- Dağıtılan NuGet paketleri yalnızca Velopack 1.2.161 ve QRCoder 1.9.0 (ikisi MIT). .NET Runtime/WPF/System.* sürümünü 10.0 yazdım, tam sürüm numarası yazılmadı. Test paketleri yazılmadı.
- Android platform-tools (adb), SudoVDA sürücüsü ve host'un kendi bağımlılıkları (FFmpeg vb.) için lisans listede olmadığından tabloda "doğrulanmadı" yazıyor. Bunları siz doğrulayın.
- Hakkında/tooltip metni ve publish kopyalaması donanımda ve CI'da denenmedi.
