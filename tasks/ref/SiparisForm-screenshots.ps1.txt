# MyG Sipariş Form ekran görüntülerini demo veriyle docs\screenshots klasörüne alır.
# Geliştirici aracı: tools\ klasörü CI'da derlenmez, kurulum paketine ve release'e girmez.
# Gerçek ortak klasöre ve ayarlara dokunmaz: %TEMP% altında uydurma bir katalog ve listeler kurulur.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'docs\screenshots'
$bin = Join-Path $env:TEMP 'myg-screenshots\SiparisForm'

dotnet build (Join-Path $PSScriptRoot 'Screenshots\Screenshots.csproj') -c Release -o $bin --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız' }
& (Join-Path $bin 'MyG.SiparisForm.Screenshots.exe') $out
if ($LASTEXITCODE -ne 0) { throw 'Ekran görüntüsü alınamadı' }
Remove-Item (Join-Path $env:TEMP 'myg-screenshots\SiparisForm-demo-veri') -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Ekran görüntüleri: $out"
