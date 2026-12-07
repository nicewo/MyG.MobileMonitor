# MyG MobileMonitor

Eski Android telefon ve tabletleri Windows PC'ye **kablosuz ek monitör** olarak bağlayan istemci uygulaması. MYG Tech tarafından geliştirilmektedir.

- PC tarafında [Apollo](https://github.com/ClassicOldSong/Apollo) ile birlikte çalışır; Apollo'nun sanal ekran (virtual display) özelliği sayesinde tablet, Windows'ta gerçek bir ek ekran olarak görünür.
- Dikey/yatay otomatik yönlendirme, dokunmatik → fare/touchpad modları, düşük gecikmeli H.264/HEVC/AV1 akış.
- Paket adı: `com.myg.mobilemonitor`

## Kurulum

En güncel APK: [Releases](https://github.com/nicewo/MyG.MobileMonitor/releases/latest)

Cihazın 64-bit ise `arm64-v8a`, eski 32-bit cihazlarda `armeabi-v7a` APK'sını kurun. Play Store dışından kurulduğu için "Bilinmeyen kaynaklara izin ver" gerekir.

## Derleme

Android Studio (güncel sürüm) + SDK Manager'dan NDK ve CMake. Proje kökünü açıp `nonRoot_gameRelease` varyantını derleyin.

## Lisans ve kaynak

Bu proje **GPL-3.0** lisanslıdır (bkz. `LICENSE.txt`).

[Artemis Android](https://github.com/ClassicOldSong/moonlight-android) (ClassicOldSong) tabanlıdır; Artemis ise [Moonlight Android](https://github.com/moonlight-stream/moonlight-android) (Moonlight Game Streaming Project) çatalıdır. Bu sürüm MYG Tech tarafından değiştirilmiştir: uygulama kimliği, adı, ikonu ve MyG MobileMonitor'a özgü geliştirmeler. Orijinal README: `README.upstream.md`.
