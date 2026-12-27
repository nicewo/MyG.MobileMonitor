using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MyG.MobileMonitor.Devices;

namespace MyG.MobileMonitor.Services;

/// <summary>
/// USB kablo modu. Görüntü/ses/kontrol UDP olduğu için adb port yönlendirmesi (yalnız TCP) yetmez;
/// bunun yerine tabletin USB tethering'i (RNDIS) açılır ve kablo üzerinden gerçek bir ağ kurulur.
/// Akış (tablet takılınca, her şey otomatik):
///  1) adb ile cihaz görülür (tablette "USB hata ayıklama" bir kere açılmış ve PC'ye izin verilmiş olmalı)
///  2) uygulama yoksa ya da PC'dekinden eskiyse PC paketindeki APK kurulur
///  3) USB tethering açılır (Ayarlar'daki anahtara adb ile dokunulur; yedek: svc usb), PC'de RNDIS ağı belirir
///  4) PC'nin internetini tablete kaçırmasın diye RNDIS ağının önceliği en düşüğe çekilir
///  5) tablet uygulaması kablodaki PC IP'siyle açılır; ilk seferde OTP ile PIN'siz eşleşir
/// </summary>
public sealed class UsbLink
{
    const string Package = QrPairingServer.AndroidPackage;

    readonly Func<string, string, Task<(string otp, string passphrase)>> _requestOtp;   // (seri, model)
    readonly Func<string, UsbDecision> _decide;     // DevicePolicyService kararı (seri → güven)
    readonly Func<string, bool> _isStreaming;       // bu kablodaki cihaz şu an yayın alıyor mu (kablo çekilince Wi-Fi'den sürer)
    readonly AppSettings _settings;
    readonly TetherLoss _tetherLoss = new();
    readonly HashSet<string> _ready = new();      // bu oturumda kurulumu tamamlanan cihazlar
    // Kullanıcının bu takılışta eşleştirmesine izin verdiği yeni cihazlar (seri no). UI iş parçacığından yazılır.
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _approved = new();
    readonly HashSet<string> _hold = new();        // bağlantısı koptu, yeniden bağlanma kapalı: kullanıcı "Bağlan" diyene kadar bekler
    readonly Dictionary<string, string> _models = new();
    readonly ReconnectBackoff _backoff = new();
    readonly SemaphoreSlim _wake = new(0, 1);
    string? _lastReady;                             // en son kurulan seri; kablo çekildikten sonra durum yazısı için
    string? _attempting;                            // kurulumu sürmekte olan seri (başarısızlık sayacı için)

    /// <summary>Son adb taraması (keşif listesi için). Keşif hiçbir kurulum başlatmaz.</summary>
    public IReadOnlyList<AdbScanEntry> Scan { get; private set; } = [];
    public event Action? ScanChanged;

    /// <summary>USB'de bulunan, henüz eşleşmemiş ve kullanıcı onayı bekleyen cihaz. Onaysız hiçbir kurulum yapılmaz.</summary>
    public (string Serial, string Model)? PendingApproval { get; private set; }

    /// <summary>Kullanıcı onayı: bu cihaz için uygulama kurulumu, USB ağı ve eşleştirme başlatılabilir.</summary>
    public void Approve(string serial)
    {
        _approved[serial] = 0;
        _backoff.Reset(serial);
        lock (_hold) _hold.Remove(serial);
        Poke();
        if (PendingApproval?.Serial == serial) PendingApproval = null;
        SetStatus("USB cihazı onaylandı, kurulum başlıyor…");
    }
    CancellationTokenSource? _cts;

    public string Status { get; private set; } = "";
    public event Action? StatusChanged;

    public UsbLink(AppSettings settings, Func<string, UsbDecision> decide, Func<string, string, Task<(string otp, string passphrase)>> requestOtp,
        Func<string, bool>? isStreaming = null)
    {
        _isStreaming = isStreaming ?? (_ => false);
        _settings = settings;
        _requestOtp = requestOtp;
        _decide = decide;
    }

    /// <summary>Bağlantısı koptu ve yeniden bağlanma kapalı: kullanıcı "Bağlan" diyene kadar otomatik kurulmaz.</summary>
    public bool IsHeld(string serial) { lock (_hold) return _hold.Contains(serial); }

    /// <summary>Bekleme süresini beklemeden hemen bir tarama yapar.</summary>
    public void Poke()
    {
        try { if (_wake.CurrentCount == 0) _wake.Release(); } catch (SemaphoreFullException) { }
    }

    /// <summary>Manuel yenileme: başarısızlık sayaçlarını sıfırlar ve hemen tarar.</summary>
    public void Refresh()
    {
        _backoff.Clear();
        Poke();
    }

    public static string AdbExe => Path.Combine(AppContext.BaseDirectory, "adb", "adb.exe");
    public static bool HasAdb => File.Exists(AdbExe);
    public bool IsRunning => _cts is { IsCancellationRequested: false };

    /// <summary>Bu çalıştırmada adb ile otomatik kurulum mu (true), yoksa kullanıcının açtığı USB tethering'i izleme mi (false).</summary>
    public bool AdbMode { get; private set; }

    public void Start()
    {
        if (IsRunning) return;
        AdbMode = _settings.UsbDebugSetup;
        if (AdbMode && !HasAdb) { SetStatus("USB modu için adb bulunamadı (geliştirme derlemesi)."); return; }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        bool adb = AdbMode;
        _ = Task.Run(async () =>
        {
            if (adb) await Adb(ct, "start-server");
            while (!ct.IsCancellationRequested)
            {
                try { if (adb) await TickAsync(ct); else ManualTick(); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    if (_attempting is { } a) _backoff.Failure(a);
                    SetStatus("USB: " + ex.Message);
                }
                _attempting = null;
                try { await _wake.WaitAsync(3000, ct); } catch { break; }
            }
        }, ct);
    }

    /// <summary>Durdurur ve adb sunucusunu kapatır (arka planda süreç kalmasın).</summary>
    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _ready.Clear();
        _models.Clear();
        lock (_hold) _hold.Clear();
        _backoff.Clear();
        PublishScan([]);
        if (AdbMode && HasAdb) _ = Adb(CancellationToken.None, "kill-server");
        _metricSetFor = null;
        SetStatus("");
    }

    string? _metricSetFor;

    /// <summary>
    /// adb kapalı mod: telefona hiçbir komut gönderilmez. Kullanıcı telefonda USB tethering'i açınca PC'de beliren
    /// ağ bağdaştırıcısının önceliği düşürülür (PC'nin interneti telefona kaçmasın); bağlantıyı telefondaki uygulama başlatır.
    /// </summary>
    void ManualTick()
    {
        if (FindRndis() is not { } r)
        {
            _metricSetFor = null;
            SetStatus("Telefonda USB tethering'i açın (Ayarlar → Ağ/Bağlantı paylaşımı → USB tethering), sonra MyG uygulamasından bu PC'yi seçin.");
            return;
        }
        if (_metricSetFor != r.name)
        {
            Run("netsh.exe", $"interface ipv4 set interface interface=\"{r.name}\" metric=9999");
            Run("netsh.exe", $"interface ipv6 set interface interface=\"{r.name}\" metric=9999");
            _metricSetFor = r.name;
        }
        SetStatus($"USB ağı hazır ({r.ip}). Telefonda MyG uygulamasını açıp '{Environment.MachineName}' seçin; ilk seferde PIN ile eşleştirin.");
    }

    async Task TickAsync(CancellationToken ct)
    {
        var lines = (await Adb(ct, "devices")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(1).Select(l => l.Split('\t')).Where(p => p.Length == 2).ToList();

        var present = lines.Select(p => p[0]).ToHashSet();
        _ready.RemoveWhere(s => !present.Contains(s));   // çıkarılan cihaz: takılınca baştan kurulur
        foreach (var s in _approved.Keys.Where(s => !present.Contains(s))) _approved.TryRemove(s, out _);   // onay takılış başına
        if (PendingApproval is { } pending && !present.Contains(pending.Serial)) PendingApproval = null;
        lock (_hold) _hold.RemoveWhere(s => !present.Contains(s));
        foreach (var s in _models.Keys.Where(s => !present.Contains(s)).ToList()) _models.Remove(s);
        _backoff.RetainOnly(present);
        _tetherLoss.RetainOnly(present);

        // Keşif: yetkili her cihazın modelini bir kez oku, listeyi yayınla (kurulum yok)
        foreach (var p in lines.Where(p => p[1] == "device" && !_models.ContainsKey(p[0])))
        {
            var m = (await Shell(ct, p[0], "getprop ro.product.model")).Trim();
            _models[p[0]] = m.Length == 0 ? p[0] : m;
        }
        PublishScan(lines.Select(p => new AdbScanEntry(p[0], p[1], _models.GetValueOrDefault(p[0]))).ToList());

        if (lines.Count == 0)
        {
            SetStatus(_lastReady is { } last && _isStreaming(last)
                ? "USB kablo çıkarıldı, yayın Wi-Fi'den sürüyor. Kablo takılınca USB ağı yeniden açılır."
                : "Tableti USB kabloyla tak. (Tablette bir kere: Geliştirici seçenekleri → USB hata ayıklama açık olmalı)");
            return;
        }
        if (lines.All(p => p[1] == "unauthorized"))
        {
            SetStatus("Tablette çıkan \"USB hata ayıklamaya izin verilsin mi?\" sorusuna \"Her zaman izin ver\" deyip onayla.");
            return;
        }

        // Öncelik: kurulumu bitmiş cihaz (oturum korunur) → güvenilen/onaylanan cihaz → ilk cihaz (onay ister)
        var devices = lines.Where(p => p[1] == "device").Select(p => p[0]).ToList();
        if (devices.Count == 0)
        {
            SetStatus("USB cihazı henüz hazır değil (adb: " + string.Join(", ", lines.Select(p => p[1]).Distinct()) + "). Kabloyu çıkarıp takmayı deneyin.");
            return;
        }
        bool IsAuto(string s) { lock (_hold) return !_hold.Contains(s) && _decide(s).Trust == UsbTrust.KnownAuto; }
        var serial = devices.FirstOrDefault(_ready.Contains)
                     ?? devices.FirstOrDefault(s => IsAuto(s) || _approved.ContainsKey(s))
                     ?? devices[0];
        var rndis = FindRndis();

        var model = _models.GetValueOrDefault(serial) ?? serial;
        if (_ready.Contains(serial))
        {
            // Kablo çekilirken ağ, adb'den önce kaybolur: tek boş tarama kopma sayılmaz (cihaz sonraki taramada zaten listeden düşer)
            if (_tetherLoss.IsLost(serial, rndis is not null))
            {
                // Tethering koptu: profil izin veriyorsa tekrar kurulur, vermiyorsa kullanıcı "Bağlan" der
                _ready.Remove(serial);
                if (!_decide(serial).AutoReconnect)
                {
                    lock (_hold) _hold.Add(serial);
                    _approved.TryRemove(serial, out _);
                    SetStatus($"{model}: USB bağlantısı koptu. Yeniden bağlanmak için Keşfedilen cihazlar'dan \"Bağlan\"a basın.");
                    PublishScan(Scan.ToList());   // cihaz keşif listesine geri döner
                }
            }
            return;
        }

        // USB ağı tek bağdaştırıcıyla çalışır: bir cihaz kuruluyken ikincisi için kurulum başlatılmaz
        if (_ready.Count > 0 && !_ready.Contains(serial))
        {
            SetStatus($"USB'de aynı anda tek cihaz desteklenir. {model} için önce diğer cihazın kablosunu çıkarın.");
            return;
        }

        // 1b) Keşif eşleştirme başlatmaz. Otomatik kurulum yalnızca DevicePolicyService izin verirse (KnownAuto);
        // diğer her durumda kullanıcı keşif listesinden "Eşleştir" / "Bağlan" der. Seri numarası tek başına güven kaynağı değildir.
        var decision = _decide(serial);
        bool trusted = decision.Trust != UsbTrust.Unknown;
        if (!IsAuto(serial) && !_approved.ContainsKey(serial))
        {
            PendingApproval = (serial, model);
            SetStatus(trusted
                ? $"{model} USB ile bulundu ({decision.Reason}). Bağlanmak için Keşfedilen cihazlar'dan \"Bağlan\"a basın."
                : $"{model} USB ile bulundu. Eşleştirmek için Keşfedilen cihazlar'dan \"Eşleştir\"e basın.");
            return;
        }

        // Sınırlı yeniden deneme: bozuk kurulum tableti her 3 sn'de kurcalamasın
        if (!_backoff.CanAttempt(serial, out var wait))
        {
            SetStatus(_backoff.IsExhausted(serial)
                ? $"{model}: kurulum {ReconnectBackoff.MaxFailures} kez başarısız oldu. Kabloyu çıkarıp takın ya da \"Yenile\"ye basın."
                : $"{model}: {Math.Ceiling(wait.TotalSeconds)} sn sonra yeniden denenecek.");
            return;
        }
        _attempting = serial;

        // Yayın Wi-Fi'den sürüyor: kablo ağı, tableti olabildiğince az bölerek açılır
        var streaming = trusted && _isStreaming(serial);

        // 2) Uygulama
        var installed = (await Shell(ct, serial, $"pm list packages {Package}")).Contains($"package:{Package}");
        if (!installed)
        {
            if (!QrPairingServer.HasApk)
            {
                SetStatus($"{model}: uygulama kurulu değil. QR ile ekle'den kurun.");
                Fail(serial);
                return;
            }
            SetStatus($"{model}: uygulama kuruluyor…");
            var r = await Adb(ct, "-s", serial, "install", "-r", QrPairingServer.ApkPath);
            if (!r.Contains("Success")) { SetStatus($"{model}: uygulama kurulamadı. {Last(r)}"); Fail(serial); return; }
        }
        else if (!streaming && QrPairingServer.HasApk && QrPairingServer.ApkVersion is { } apk &&
                 await InstalledVersionCodeAsync(ct, serial) is { } current && current < apk.code)
        {
            // Tablettaki sürüm PC'dekinden eski: sessizce güncelle (-r ayarları ve eşleşmeyi korur)
            SetStatus($"{model}: uygulama güncelleniyor ({apk.name})…");
            var r = await Adb(ct, "-s", serial, "install", "-r", QrPairingServer.ApkPath);
            if (!r.Contains("Success"))
            {
                // Farklı imzalı eski kurulum vb. — bağlantıyı engellemesin, eski sürümle devam et
                SetStatus($"{model}: güncelleme kurulamadı, mevcut sürümle devam ediliyor. {Last(r)}");
                await Task.Delay(3000, ct);
            }
        }

        // 3) USB tethering
        if (rndis is null)
        {
            SetStatus($"{model}: USB ağı açılıyor…");
            // "svc usb setFunction(s) rndis" yalnız USB modunu değiştirir, tethering'i (DHCP/IP) başlatmaz ve
            // adb'yi düşürebilir. Her sürümde çalışan yol: Ayarlar'daki "USB tethering" anahtarına dokunmak.
            if (await TryUiTetherAsync(ct, serial, streaming))
                rndis = await WaitRndisAsync(ct, TimeSpan.FromSeconds(15));
            if (rndis is null)
            {
                SetStatus($"{model}: USB ağı açılıyor (yedek yöntem)…");
                var sdk = int.TryParse((await Shell(ct, serial, "getprop ro.build.version.sdk")).Trim(), out var v) ? v : 0;
                await Shell(ct, serial, sdk >= 28 ? "svc usb setFunctions rndis" : "svc usb setFunction rndis,adb");
                rndis = await WaitRndisAsync(ct, TimeSpan.FromSeconds(12));
            }
            if (rndis is null)
            {
                SetStatus($"{model}: USB ağı açılamadı. Tablette Ayarlar → Ağ/Bağlantı paylaşımı → \"USB tethering\"i açın.");
                Fail(serial);
                return;
            }
        }

        // 4) PC'nin interneti tablete gitmesin
        Run("netsh.exe", $"interface ipv4 set interface interface=\"{rndis.Value.name}\" metric=9999");
        Run("netsh.exe", $"interface ipv6 set interface interface=\"{rndis.Value.name}\" metric=9999");

        // Yayını süren tablet kabloya kendisi geçer; bağlantı ekranı üstüne açılmaz. Yayın Ayarlar ekranı yüzünden kapandıysa normal akış sürer
        if (streaming && await WaitStreamingAsync(ct, serial, TimeSpan.FromSeconds(20)))
        {
            Complete(serial);
            SetStatus($"{model}: USB ağı hazır ({rndis.Value.ip}). Yayın sürüyor.");
            return;
        }

        // 5) Uygulamayı kablodaki adresle aç (ilk seferde OTP ile eşleş)
        var ip = rndis.Value.ip;
        var name = Uri.EscapeDataString(Environment.MachineName);
        string url;
        if (trusted)
        {
            url = $"mygmm://{ip}:{EngineHost.BasePort}?name={name}";
        }
        else
        {
            // Kullanıcı onayladı: tek kullanımlık OTP. Uygulama zaten eşleşmişse yeniden eşleşmez, sadece bağlanır.
            var (otp, pass) = await _requestOtp(serial, model);
            url = $"mygmm://{ip}:{EngineHost.BasePort}?pin={otp}&passphrase={pass}&name={name}";
        }
        await Shell(ct, serial, $"am start -a android.intent.action.VIEW -d '{url}' {Package}");

        Complete(serial);
        SetStatus($"{model}: USB ile bağlı ({ip}). Tablette bu PC'ye dokun.");
    }

    void Complete(string serial)
    {
        _ready.Add(serial);
        _lastReady = serial;
        _backoff.Reset(serial);
        _attempting = null;
    }

    /// <summary>Cihaz Ayarlar ekranından sonra yayına döndü mü. Motorun listesi 3 sn'de bir yenilendiği için iki kez art arda görülmesi beklenir.</summary>
    async Task<bool> WaitStreamingAsync(CancellationToken ct, string serial, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        for (int seen = 0; DateTime.UtcNow < end;)
        {
            await Task.Delay(3000, ct);
            seen = _isStreaming(serial) ? seen + 1 : 0;
            if (seen == 2) return true;
        }
        return false;
    }

    void Fail(string serial)
    {
        _backoff.Failure(serial);
        _attempting = null;
    }

    void PublishScan(IReadOnlyList<AdbScanEntry> scan)
    {
        Scan = scan;
        ScanChanged?.Invoke();
    }

    async Task<(string name, string ip)?> WaitRndisAsync(CancellationToken ct, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            if (FindRndis() is { } r) return r;
            await Task.Delay(1000, ct);
        }
        return null;
    }

    /// <summary>Android USB tethering'in PC'de oluşturduğu ağ bağdaştırıcısı ve PC'nin oradaki IPv4 adresi.</summary>
    static (string name, string ip)? FindRndis()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (!LocalAddresses.IsUsbTether(ni.Description)) continue;
            var ip = ni.GetIPProperties().UnicastAddresses
                .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !u.Address.ToString().StartsWith("169.254."));
            if (ip is not null) return (ni.Name, ip.Address.ToString());
        }
        return null;
    }

    Task<string> Shell(CancellationToken ct, string serial, string command) => Adb(ct, "-s", serial, "shell", command);

    /// <summary>Tablette kurulu uygulamanın versionCode'u ("versionCode=10 minSdk=21 targetSdk=34"). Okunamazsa null.</summary>
    async Task<int?> InstalledVersionCodeAsync(CancellationToken ct, string serial)
    {
        var o = await Shell(ct, serial, $"dumpsys package {Package}");
        var m = System.Text.RegularExpressions.Regex.Match(o, @"versionCode=(\d+)");
        return m.Success && int.TryParse(m.Groups[1].Value, out var v) ? v : null;
    }

    static readonly System.Text.RegularExpressions.Regex TetherLabel = new(
        @"<node\b[^>]*?\btext=""(?<t>[^""]*)""[^>]*?\bbounds=""\[(?<x1>\d+),(?<y1>\d+)\]\[(?<x2>\d+),(?<y2>\d+)\]""",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Tablette Ayarlar → Bağlantı paylaşımı'nı açıp "USB tethering" satırına dokunur (ekran kilidi PIN'siz olmalı).</summary>
    async Task<bool> TryUiTetherAsync(CancellationToken ct, string serial, bool streaming)
    {
        // Yayın sürerken Ayarlar kapatılınca altındaki yayın ekranına dönülür; yoksa ana ekrana
        var clear = streaming ? "--activity-clear-task " : "";
        var leave = streaming ? "input keyevent KEYCODE_BACK" : "input keyevent KEYCODE_HOME";
        await Shell(ct, serial, "input keyevent KEYCODE_WAKEUP");
        await Shell(ct, serial, "wm dismiss-keyguard");
        await Shell(ct, serial, "input keyevent 82");
        var r = await Shell(ct, serial, $"am start -W {clear}-n com.android.settings/.TetherSettings");
        if (r.Contains("Error", StringComparison.OrdinalIgnoreCase))
            r = await Shell(ct, serial, $"am start -W {clear}-n 'com.android.settings/.Settings$TetherSettingsActivity'");
        if (r.Contains("Error", StringComparison.OrdinalIgnoreCase)) return false;
        await Task.Delay(1500, ct);

        await Shell(ct, serial, "uiautomator dump /sdcard/myg_ui.xml");
        var xml = await Shell(ct, serial, "cat /sdcard/myg_ui.xml");
        await Shell(ct, serial, "rm -f /sdcard/myg_ui.xml");

        foreach (System.Text.RegularExpressions.Match m in TetherLabel.Matches(xml))
        {
            var t = m.Groups["t"].Value;
            if (!t.Contains("USB", StringComparison.OrdinalIgnoreCase)) continue;
            if (!(t.Contains("tether", StringComparison.OrdinalIgnoreCase) || t.Contains("paylaş", StringComparison.OrdinalIgnoreCase))) continue;
            var x = (int.Parse(m.Groups["x1"].Value) + int.Parse(m.Groups["x2"].Value)) / 2;
            var y = (int.Parse(m.Groups["y1"].Value) + int.Parse(m.Groups["y2"].Value)) / 2;
            await Shell(ct, serial, $"input tap {x} {y}");
            await Task.Delay(2500, ct);
            await Shell(ct, serial, leave);
            return true;
        }
        await Shell(ct, serial, leave);
        return false;
    }

    internal static async Task<string> Adb(CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo(AdbExe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            // Tablet çıktısı UTF-8 (ör. "USB bağlantı paylaşımı"); konsol kod sayfasıyla okunursa Türkçe harfler bozulur
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        // İstemciyi hemen iş nesnesine al: başlattığı adb sunucusu da aynı iş nesnesinde doğar,
        // uygulama çökse bile Windows ikisini de kapatır
        KillOnCloseJob.Assign(p);
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(120));   // APK kurulumu uzun sürebilir
        try { await p.WaitForExitAsync(timeout.Token); }
        catch { try { p.Kill(true); } catch { } throw; }
        AdoptAdbServer();
        return await outTask + await errTask;
    }

    static readonly HashSet<int> _adopted = new();

    /// <summary>
    /// Bizim adb.exe'mizden çalışan sunucu henüz iş nesnesinde değilse ekler (istemci atanmadan önce sunucuyu
    /// başlatmış olabilir). Böylece çökme/Görev Yöneticisi'nden sonlandırmada adb arkada kalmaz.
    /// </summary>
    static void AdoptAdbServer()
    {
        lock (_adopted)
        foreach (var proc in Process.GetProcessesByName("adb"))
        {
            using (proc)
            {
                try
                {
                    if (_adopted.Contains(proc.Id) || proc.HasExited) continue;
                    var path = proc.MainModule?.FileName;
                    if (path is null || !string.Equals(Path.GetFullPath(path), Path.GetFullPath(AdbExe), StringComparison.OrdinalIgnoreCase)) continue;
                    KillOnCloseJob.Assign(proc);
                    _adopted.Add(proc.Id);
                }
                catch { /* erişilemeyen ya da kapanmış süreç */ }
            }
        }
    }

    static string Last(string s) => s.Trim().Split('\n').LastOrDefault()?.Trim() ?? "";

    static void Run(string file, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true })!;
            p.WaitForExit(10000);
        }
        catch { }
    }

    void SetStatus(string s)
    {
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke();
    }
}
