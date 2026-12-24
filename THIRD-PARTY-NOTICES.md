# Üçüncü taraf bildirimleri

MyG MobileMonitor © 2026 Muhammed Yusuf Gültekin (MYG TECH). Proje **GPL-3.0** ile lisanslıdır (`LICENSE.txt`).

Bu dosya, kurulumla dağıtılan üçüncü taraf bileşenlerin adını, sürümünü, lisansını ve bağlantısını listeler. Üçüncü tarafların telif ve lisans bildirimleri kendi kaynaklarında olduğu gibi korunur.

## Yukarı akış projeleri (değiştirilmiş türevler)

| Bileşen | Yukarı akış | Lisans | Bağlantı | Değişiklik |
|---|---|---|---|---|
| `android/` (istemci) | Artemis Android (ClassicOldSong), Moonlight Android (moonlight-stream) çatalı | GPL-3.0 | https://github.com/ClassicOldSong/moonlight-android · https://github.com/moonlight-stream/moonlight-android | MYG Tech tarafından değiştirildi: ad, kimlik, ikonlar ve MyG MobileMonitor'a özgü geliştirmeler |
| `host/` (yayın motoru, `engine\sunshine.exe`) | Apollo (ClassicOldSong), Sunshine (LizardByte) çatalı | GPL-3.0 | https://github.com/ClassicOldSong/Apollo · https://github.com/LizardByte/Sunshine | MYG Tech tarafından değiştirildi: ad, kimlik, ikonlar, servis adları ve MyG MobileMonitor'a özgü geliştirmeler |

Yukarı akış lisans metinleri ve bildirimleri `host/LICENSE`, `host/NOTICE` ve kaynak dosya başlıklarında korunur. Orijinal README dosyaları `README.upstream.md` adıyla ilgili klasörlerdedir. Host'un kendi üçüncü parti bağımlılıkları (FFmpeg vb.) için `host/` altındaki lisans dosyalarına bakın; bu dosyada ayrıca doğrulanmadı.

## PC uygulaması (`desktop/`) paketleri

| Paket | Sürüm | Lisans | Bağlantı |
|---|---|---|---|
| Velopack | 1.2.161 | MIT | https://github.com/velopack/velopack |
| QRCoder | 1.9.0 | MIT | https://github.com/codebude/QRCoder |
| .NET Runtime / WPF / System.* | 10.0 | MIT | https://github.com/dotnet/runtime |

## Kurulumla birlikte gelen diğer bileşenler

| Bileşen | Sürüm | Lisans | Bağlantı |
|---|---|---|---|
| Android platform-tools (`adb`, USB kablo modu) | CI'da indirilir | doğrulanmadı | https://developer.android.com/tools/releases/platform-tools |
| SudoVDA sanal ekran sürücüsü (host ile gelir) | doğrulanmadı | doğrulanmadı | https://github.com/ClassicOldSong/Apollo |
