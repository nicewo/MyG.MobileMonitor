using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using MyG.MobileMonitor.Deck.Protocol;

namespace MyG.MobileMonitor.Services;

/// <summary>Bir cihazdan okunan anlık pil/şarj bilgisi.</summary>
/// <param name="Port">Tabletin portu nasıl tanıdığı: SDP (normal USB, ~0,5 A), CDP (veri+şarj portu, ~1,5 A),
/// DCP (adaptör, veri yok), "-" (cihaz söylemiyor).</param>
/// <param name="InputmA">Cihazın kendine koyduğu giriş akımı sınırı (mA), 0 = okunamadı.</param>
/// <param name="Plugged">Kablo ya da kablosuz şarj takılı. adb yalnız kablodaki cihazı okuduğu için orada hep true.</param>
public sealed record ChargeReading(string Serial, string Model, double Watts, int Percent, string Status,
    string Port = "-", int InputmA = 0, bool Plugged = true)
{
    /// <summary>GetCultureInfo: Windows'taki kişisel ondalık ayırıcı ayarından etkilenmez, hep virgül.</summary>
    static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public bool IsCharging => Plugged && Status == "Charging";
    public bool IsFull => Plugged && Status == "Full";
    /// <summary>Kablodan beslenip pil ne dolup ne boşalıyor (örn. PC portu tam tüketim kadar akım veriyor).</summary>
    public bool IsHolding => Plugged && !IsCharging && !IsFull && Watts < 0.3;
    public bool IsDraining => !IsCharging && !IsFull && !IsHolding;

    /// <summary>Göstergedeki durum: "⚡ 7,5 W", "⚡ Dolu"; fişte değilken harcama "-1,8 W".</summary>
    public string StateText =>
        !Plugged ? string.Format(Tr, "-{0:0.0} W", Watts)
        : IsFull ? "⚡ Dolu"
        : IsCharging ? string.Format(Tr, "⚡ {0:0.0} W", Watts)
        : IsHolding ? "🔌 USB'den besleniyor"
        : string.Format(Tr, "▼ {0:0.0} W", Watts);
}

/// <summary>
/// İki kaynağı tek listede toplar (<see cref="ChargeBoard"/>): eşleşmiş cihazdaki uygulamanın raporları ve USB'deki
/// cihazların adb ile saniyede bir okunan bataryası (USB hata ayıklama açıksa; yoksa raporlar tek başına çalışır).
/// adb tarafında her cihaz için tek bir kalıcı "adb shell" döngüsü kullanılır.
/// Root'lu Samsung'larda USB yüksek akım modu da açılır (PC portundan daha hızlı şarj).
/// </summary>
public sealed class ChargeMonitor
{
    /// <summary>Takılı cihazların güncel listesi (boş liste = cihaz yok / izleme kapalı).</summary>
    public event Action<IReadOnlyList<ChargeReading>>? Updated;

    readonly object _gate = new();
    readonly ChargeBoard _board = new();
    readonly ConcurrentDictionary<string, CancellationTokenSource> _streams = new();
    CancellationTokenSource? _cts;

    const string Script =
        "d=/sys/class/power_supply/battery; " +
        "m=$(getprop ro.product.model | tr ' ' '_'); " +
        // Port tipi: önce standart usb_type ("[SDP] DCP CDP"), sonra Samsung kablo kodu (battery/online), sonra usb/type
        """pt() { u=$(cat /sys/class/power_supply/*/usb_type 2>/dev/null | sed -n 's/.*\[\([A-Z_]*\)\].*/\1/p' | grep -vi unknown | head -1); [ -n "$u" ] && { echo $u; return; }; """ +
        """case $(cat $d/online 2>/dev/null) in 3|5) echo DCP; return;; 4) echo SDP; return;; 6) echo CDP; return;; esac; """ +
        """case $(cat /sys/class/power_supply/usb/type 2>/dev/null) in USB) echo SDP;; USB_DCP) echo DCP;; USB_CDP) echo CDP;; *) echo -;; esac; }; """ +
        // Giriş akımı sınırı (µA ya da mA): MTK/Qualcomm input_current_limit, Samsung sec-charger, genel usb/current_max
        """il() { for f in /sys/class/power_supply/*/input_current_limit /sys/class/power_supply/sec-charger/current_now /sys/class/power_supply/usb/current_max; do [ -f $f ] || continue; v=$(cat $f 2>/dev/null); case "$v" in ''|0|-*) continue;; esac; echo $v; return; done; echo 0; }; """ +
        "while true; do echo \"MYG $m $(cat $d/current_now) $(cat $d/voltage_now) $(cat $d/capacity) $(pt) $(il) $(cat $d/status)\"; sleep 1; done";

    public void Start()
    {
        CancellationToken ct;
        lock (_gate)
        {
            if (_cts is not null) return;
            _cts = new CancellationTokenSource();
            ct = _cts.Token;
        }
        _ = Task.Run(() => ExpireAsync(ct));
        if (UsbLink.HasAdb) _ = Task.Run(() => WatchDevicesAsync(ct));
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate) { cts = _cts; _cts = null; }
        cts?.Cancel();
        foreach (var s in _streams.Values) s.Cancel();
        _streams.Clear();
        Change(b => { b.Clear(); return true; });
    }

    /// <summary>Uygulamanın doğrulanmış raporu; izleme kapalıyken yok sayılır.</summary>
    public void Report(string deviceId, ChargeReport report) => Change(b =>
    {
        if (_cts is null) return false;
        b.Report(deviceId, report);
        return true;
    });

    /// <summary>Cihazın bağlantısı kapandı.</summary>
    public void ReportLost(string deviceId) => Change(b => b.RemoveReport(deviceId));

    /// <summary>Cihazın arka plan oturumu açıldı ya da kapandı. İzleme kapalıyken de tutulur: oturum ayardan önce açılmış olabilir.</summary>
    public void SetBackground(string deviceId, bool open) => Change(b => { b.SetBackground(deviceId, open); return false; });

    /// <summary>
    /// Değişikliği uygular; <paramref name="change"/> true dönerse listeyi yayınlar. Yayın kilit içindedir ki eski bir liste
    /// yenisinden sonra gelip satırı ekranda bırakmasın (dinleyici beklemez, yalnız arayüz kuyruğuna ekler).
    /// </summary>
    void Change(Func<ChargeBoard, bool> change)
    {
        lock (_gate) { if (change(_board)) Updated?.Invoke(_board.Snapshot()); }
    }

    /// <summary>Raporu kesilen cihazın satırını kaldırır.</summary>
    async Task ExpireAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try { while (await timer.WaitForNextTickAsync(ct)) Change(b => b.Expire()); }
        catch (OperationCanceledException) { }
    }

    /// <summary>Takılan cihaz için akış başlatır, çıkarılanınkini kapatır.</summary>
    async Task WatchDevicesAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var serials = await UsbDevicesAsync(ct);
                foreach (var s in serials.Where(s => !_streams.ContainsKey(s)))
                {
                    var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    _streams[s] = cts;
                    _ = Task.Run(() => StreamAsync(s, cts.Token));
                }
                foreach (var gone in _streams.Keys.Where(k => !serials.Contains(k)).ToList())
                {
                    if (_streams.TryRemove(gone, out var c)) c.Cancel();
                    Change(b => b.RemoveAdb(gone));
                }
            }
            catch (OperationCanceledException) { break; }
            catch { /* adb sunucusu yeniden başlıyor olabilir */ }

            try { await Task.Delay(3000, ct); } catch { break; }
        }
    }

    /// <summary>adb'nin gördüğü USB cihazlar (ip:port biçimli kablosuz bağlantılar hariç).</summary>
    static async Task<HashSet<string>> UsbDevicesAsync(CancellationToken ct)
    {
        var set = new HashSet<string>();
        var output = await UsbLink.Adb(ct, "devices");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('\t');
            if (parts.Length == 2 && parts[1] == "device" && !parts[0].Contains(':')) set.Add(parts[0]);
        }
        return set;
    }

    async Task StreamAsync(string serial, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(UsbLink.AdbExe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var a in new[] { "-s", serial, "shell", Script }) psi.ArgumentList.Add(a);

            using var p = Process.Start(psi)!;
            KillOnCloseJob.Assign(p);
            using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
            _ = p.StandardError.ReadToEndAsync();

            string? line;
            while ((line = await p.StandardOutput.ReadLineAsync(ct)) is not null)
            {
                var r = Parse(serial, line);
                if (r is null) continue;
                Change(b =>
                {
                    if (ct.IsCancellationRequested) return false;
                    b.SetAdb(r);
                    return true;
                });
            }
        }
        catch { /* çıkarıldı ya da adb düştü */ }
        finally
        {
            // Akış bitti: izleyici cihaz hâlâ takılıysa yeniden başlatır
            _streams.TryRemove(serial, out _);
            Change(b => b.RemoveAdb(serial));
        }
    }

    static ChargeReading? Parse(string serial, string line)
    {
        var t = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length < 8 || t[0] != "MYG") return null;
        if (!double.TryParse(t[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var cur)) return null;
        if (!double.TryParse(t[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var volt)) return null;
        int.TryParse(t[4], out var pct);

        // Üreticiye göre birim (µA/mA, µV/mV) ve işaret değişiyor
        cur = Math.Abs(cur);
        var amps = cur < 20_000 ? cur / 1_000.0 : cur / 1_000_000.0;
        var volts = volt < 100_000 ? volt / 1_000.0 : volt / 1_000_000.0;
        var model = t[1].Replace('_', ' ');
        long.TryParse(t[6], out var lim);
        var inputmA = (int)(lim > 20_000 ? lim / 1_000 : lim);
        return new ChargeReading(serial, model, amps * volts, pct, string.Join(' ', t.Skip(7)), t[5], inputmA);
    }
}
