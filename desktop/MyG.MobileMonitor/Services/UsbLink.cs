using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MyG.MobileMonitor.Services;

/// <summary>
/// USB kablo modu. Görüntü/ses/kontrol UDP olduğu için adb port yönlendirmesi (yalnız TCP) yetmez;
/// bunun yerine tabletin USB tethering'i (RNDIS) açılır ve kablo üzerinden gerçek bir ağ kurulur.
/// Akış (tablet takılınca, her şey otomatik):
///  1) adb ile cihaz görülür (tablette "USB hata ayıklama" bir kere açılmış ve PC'ye izin verilmiş olmalı)
///  2) uygulama yoksa ya da PC'dekinden eskiyse PC paketindeki APK kurulur
///  3) USB tethering açılır (svc usb setFunctions rndis), PC'de RNDIS ağı belirir
///  4) PC'nin internetini tablete kaçırmasın diye RNDIS ağının önceliği en düşüğe çekilir
///  5) tablet uygulaması kablodaki PC IP'siyle açılır; ilk seferde OTP ile PIN'siz eşleşir
/// </summary>
public sealed class UsbLink
{
    const string Package = QrPairingServer.AndroidPackage;

    readonly Func<Task<(string otp, string passphrase)>> _requestOtp;
    readonly AppSettings _settings;
    readonly HashSet<string> _ready = new();      // bu oturumda kurulumu tamamlanan cihazlar
    CancellationTokenSource? _cts;

    public string Status { get; private set; } = "";
    public event Action? StatusChanged;

    public UsbLink(AppSettings settings, Func<Task<(string otp, string passphrase)>> requestOtp)
    {
        _settings = settings;
        _requestOtp = requestOtp;
    }

    public static string AdbExe => Path.Combine(AppContext.BaseDirectory, "adb", "adb.exe");
    public static bool HasAdb => File.Exists(AdbExe);
    public bool IsRunning => _cts is { IsCancellationRequested: false };

    public void Start()
    {
        if (IsRunning) return;
        if (!HasAdb) { SetStatus("USB modu için adb bulunamadı (geliştirme derlemesi)."); return; }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            await Adb(ct, "start-server");
            while (!ct.IsCancellationRequested)
            {
                try { await TickAsync(ct); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { SetStatus("USB: " + ex.Message); }
                try { await Task.Delay(3000, ct); } catch { break; }
            }
        }, ct);
    }

    /// <summary>Durdurur ve adb sunucusunu kapatır (arka planda süreç kalmasın).</summary>
    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _ready.Clear();
        if (HasAdb) _ = Adb(CancellationToken.None, "kill-server");
        SetStatus("");
    }

    async Task TickAsync(CancellationToken ct)
    {
        var lines = (await Adb(ct, "devices")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(1).Select(l => l.Split('\t')).Where(p => p.Length == 2).ToList();

        var present = lines.Select(p => p[0]).ToHashSet();
        _ready.RemoveWhere(s => !present.Contains(s));   // çıkarılan cihaz: takılınca baştan kurulur

        if (lines.Count == 0)
        {
            SetStatus("Tableti USB kabloyla tak. (Tablette bir kere: Geliştirici seçenekleri → USB hata ayıklama açık olmalı)");
            return;
        }
        if (lines.All(p => p[1] == "unauthorized"))
        {
            SetStatus("Tablette çıkan \"USB hata ayıklamaya izin verilsin mi?\" sorusuna \"Her zaman izin ver\" deyip onayla.");
            return;
        }

        var serial = lines.First(p => p[1] == "device")[0];
        var rndis = FindRndis();

        if (_ready.Contains(serial))
        {
            if (rndis is null) _ready.Remove(serial);   // tethering kapandıysa tekrar kur
            return;
        }

        var model = (await Shell(ct, serial, "getprop ro.product.model")).Trim();
        if (model.Length == 0) model = serial;

        // 2) Uygulama
        var installed = (await Shell(ct, serial, $"pm list packages {Package}")).Contains($"package:{Package}");
        if (!installed)
        {
            if (!QrPairingServer.HasApk)
            {
                SetStatus($"{model}: uygulama kurulu değil. QR ile ekle'den kurun.");
                return;
            }
            SetStatus($"{model}: uygulama kuruluyor…");
            var r = await Adb(ct, "-s", serial, "install", "-r", QrPairingServer.ApkPath);
            if (!r.Contains("Success")) { SetStatus($"{model}: uygulama kurulamadı. {Last(r)}"); return; }
        }
        else if (QrPairingServer.HasApk && QrPairingServer.ApkVersion is { } apk &&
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
            await Shell(ct, serial, "svc usb setFunctions rndis");
            rndis = await WaitRndisAsync(ct, TimeSpan.FromSeconds(12));
            if (rndis is null)
            {
                await Shell(ct, serial, "svc usb setFunction rndis");      // eski Android'ler
                rndis = await WaitRndisAsync(ct, TimeSpan.FromSeconds(12));
            }
            if (rndis is null)
            {
                SetStatus($"{model}: USB ağı açılamadı. Tablette Ayarlar → Ağ/Bağlantı paylaşımı → \"USB tethering\"i açın.");
                return;
            }
        }

        // 4) PC'nin interneti tablete gitmesin
        Run("netsh.exe", $"interface ipv4 set interface interface=\"{rndis.Value.name}\" metric=9999");
        Run("netsh.exe", $"interface ipv6 set interface interface=\"{rndis.Value.name}\" metric=9999");

        // 5) Uygulamayı kablodaki adresle aç (ilk seferde OTP ile eşleş)
        var ip = rndis.Value.ip;
        var name = Uri.EscapeDataString(Environment.MachineName);
        string url;
        if (_settings.UsbPairedSerials.Contains(serial))
        {
            url = $"mygmm://{ip}:{EngineHost.BasePort}?name={name}";
        }
        else
        {
            var (otp, pass) = await _requestOtp();
            url = $"mygmm://{ip}:{EngineHost.BasePort}?pin={otp}&passphrase={pass}&name={name}";
            _settings.UsbPairedSerials.Add(serial);
            _settings.Save();
        }
        await Shell(ct, serial, $"am start -a android.intent.action.VIEW -d '{url}' {Package}");

        _ready.Add(serial);
        SetStatus($"{model}: USB ile bağlı ({ip}). Tablette bu PC'ye dokun.");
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
            var d = ni.Description;
            if (!d.Contains("NDIS", StringComparison.OrdinalIgnoreCase) && !d.Contains("Android", StringComparison.OrdinalIgnoreCase)) continue;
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

    static async Task<string> Adb(CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo(AdbExe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(120));   // APK kurulumu uzun sürebilir
        try { await p.WaitForExitAsync(timeout.Token); }
        catch { try { p.Kill(true); } catch { } throw; }
        return await outTask + await errTask;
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
