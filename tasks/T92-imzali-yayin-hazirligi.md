---
model: sonnet
max_turns: 20
---
# İmzalı yayın için hazırlık (sertifika alındıktan sonra çalıştırılacak)

Amaç: sertifika PC'de olduğu için imzalı sürüm PC'den yayınlanacak; CI onun üstüne imzasız sürüm çıkarmasın.
- `.github/workflows/build.yml`: yalnız yayın/paketleme (vpk pack, vpk upload ve onlara hazırlık) adımları, repo değişkeni `SIGNED_RELEASE_LOCAL` `true` ise atlansın (`vars.SIGNED_RELEASE_LOCAL != 'true'`). Değişken yokken davranış AYNEN bugünkü gibi kalır. Derleme ve testler her durumda çalışır.
- Ana exe'nin Product, Company, FileDescription, Copyright ve Version bilgileri dolu ve tutarlı olsun; eksikse tamamla.
- README'ye kısa "Yayın" notu: değişkenin ne işe yaradığı.
- Sertifika, parmak izi, şifre veya anahtar hiçbir dosyaya yazılmaz. İmzalama betiği bu görevin kapsamı DIŞINDA.

## Ortak kurallar
- Arayüz metinleri Türkçe; mevcut stil kullanılır. Yeni NuGet paketi eklenmez.
- Telif satırı: `© 2026 Muhammed Yusuf Gültekin (MYG TECH)`. Üçüncü taraf telif/lisans bildirimleri silinmez, değiştirilmez.
- Hiçbir belgede veya commit metninde Claude/Anthropic adı geçmez.

## Verify
`git diff --stat` ile değişiklikleri gözden geçir; derlemeyi runner/CI yapar.
