# MyG MobileMonitor ekran görüntülerini demo veriyle docs\screenshots klasörüne alır.
# Geliştirici aracı: tools\ klasörü CI'da derlenmez, kurulum paketine ve release'e girmez.
# Motoru/Controller'ı başlatmaz; ağ, port, sürücü ve kullanıcı ayarlarına dokunmaz.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $root 'docs\screenshots'
$bin = Join-Path $env:TEMP 'myg-screenshots\MobileMonitor'

dotnet build (Join-Path $PSScriptRoot 'Screenshots\Screenshots.csproj') -c Release -o $bin --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız' }
& (Join-Path $bin 'MyG.MobileMonitor.Screenshots.exe') $out
if ($LASTEXITCODE -ne 0) { throw 'Ekran görüntüsü alınamadı' }
Write-Host "Ekran görüntüleri: $out"
