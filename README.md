# MyG MobileMonitor

Eski Android telefon ve tabletleri Windows PC'ye **kablosuz ek monitör** olarak bağlayan sistem. MYG Tech tarafından geliştirilmektedir.

| Klasör | Ne | Teknoloji |
|---|---|---|
| `android/` | Tablet/telefona kurulan istemci uygulaması (`com.myg.mobilemonitor`) | Java + NDK (Android Studio) |
| `desktop/` | PC'de kullanıcının gördüğü tek uygulama: `MyG.MobileMonitor.exe` (paylaşımı aç/kapat, PIN ile cihaz ekle, cihaz listesi, tepsi ikonu) | C# / WPF (.NET 10) |
| `host/` | Arka planda çalışan yayın motoru (`engine\sunshine.exe`); kendi arayüzü kullanılmaz | C++ / CMake (Windows: MSYS2 UCRT64) |

Host, PC'de sanal bir ekran oluşturur (SudoVDA sürücüsü); Windows bunu gerçek bir ek monitör gibi görür. İstemci bu ekranı Wi-Fi üzerinden düşük gecikmeyle gösterir, dokunmatik ve fare girişini PC'ye geri gönderir.

## Ekran görüntüleri

Görüntüler demo veriyle üretilir (`desktop/tools/screenshots.ps1`); gerçek cihaz veya ağ bilgisi içermez.

![Ana pencere](docs/screenshots/01-ana-pencere.png)

![QR ile eşleştirme](docs/screenshots/02-qr-eslestirme.png)

## Kurulum

En güncel sürümler: [Releases](https://github.com/nicewo/MyG.MobileMonitor/releases/latest)

- **Android:** 64-bit cihazda `arm64-v8a`, eski 32-bit cihazda `armeabi-v7a` APK. Play Store dışından kurulduğu için "Bilinmeyen kaynaklara izin ver" gerekir.
- **PC:** Releases'tan `MyG.MobileMonitor-win-Setup.exe`. Kurulumdan sonra program açılışta GitHub'dan yeni sürümü denetler ve kendini günceller (Velopack). Apollo/Sunshine ile aynı portları kullandığı için aynı anda yalnızca biri çalışmalıdır.

## Klonlama

```powershell
git clone --recursive https://github.com/nicewo/MyG.MobileMonitor.git
```

Android tarafının bağımlılıkları repoya gömülüdür. Host tarafının üçüncü parti bağımlılıkları (FFmpeg build-deps vb.) boyutları nedeniyle submodule olarak tutulur.

## Lisans ve kaynak

**GPL-3.0** (bkz. `LICENSE.txt`, `host/LICENSE`, `host/NOTICE`).

- `android/`: [Artemis Android](https://github.com/ClassicOldSong/moonlight-android) (ClassicOldSong) tabanlıdır; Artemis, [Moonlight Android](https://github.com/moonlight-stream/moonlight-android) çatalıdır.
- `host/`: [Apollo](https://github.com/ClassicOldSong/Apollo) (ClassicOldSong) tabanlıdır; Apollo, [Sunshine](https://github.com/LizardByte/Sunshine) (LizardByte) çatalıdır.

Her iki parça da MYG Tech tarafından değiştirilmiştir: ad, kimlik, ikonlar, servis adları ve MyG MobileMonitor'a özgü geliştirmeler. Orijinal README dosyaları `README.upstream.md` adıyla ilgili klasörlerde durur.

Kurulumla dağıtılan üçüncü taraf paketlerin (Velopack, QRCoder vb.) listesi ve lisansları için bkz. [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md). Üçüncü tarafların telif ve lisans bildirimleri değiştirilmeden korunur.

© 2026 Muhammed Yusuf Gültekin (MYG TECH)
