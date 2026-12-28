# Masaustu + Android derleme ve testleri. claude-runner her gorevden sonra bunu calistirir (0 = tamam, 1 = hata, 2 = arac yok).
Set-Location $PSScriptRoot
$jdk = "C:\Program Files\Android\openjdk\jdk-21.0.13.1"
$sdk = "C:\Program Files (x86)\Android\android-sdk"
if (-not (Test-Path $jdk) -or -not (Test-Path $sdk)) { Write-Output "JDK 21 ya da Android SDK yok"; exit 2 }
$env:JAVA_HOME = $jdk; $env:ANDROID_HOME = $sdk; $env:MYG_BUILD_TOOLS = "37.0.0"
Push-Location desktop
$o = dotnet build MyG.MobileMonitor.slnx -v q --nologo 2>&1 | Out-String; $k = $LASTEXITCODE
if ($k -eq 0) { $o = dotnet test --solution MyG.MobileMonitor.slnx --no-build 2>&1 | Out-String; $k = $LASTEXITCODE }
Pop-Location
if ($k -ne 0) { Write-Output $o; exit 1 }
Write-Output "masaustu ok"
Push-Location android
$o = cmd /c "gradlew.bat --no-daemon compileNonRoot_gameDebugJavaWithJavac --console=plain -q 2>&1" | Out-String; $k = $LASTEXITCODE
Pop-Location
if ($k -ne 0) { Write-Output $o; exit 1 }
Write-Output "android ok"
exit 0
