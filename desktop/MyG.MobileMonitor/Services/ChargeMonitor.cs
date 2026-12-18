using System.Diagnostics;
using System.Globalization;

namespace MyG.MobileMonitor.Services;

/// <summary>Telefondan okunan anlık şarj bilgisi.</summary>
public sealed record ChargeReading(string Serial, double Watts, int Percent, string Status)
{
    public bool IsPlugged => Status is "Charging" or "Full" or "Not charging";
    public bool IsFull => Status == "Full";
}

/// <summary>
/// USB ile takılı Android cihazın bataryaya giren gücünü adb üzerinden saniyede bir okur.
/// Paylaşımın açık olması gerekmez; cihazda "USB hata ayıklama" açık ve PC'ye izin verilmiş olmalı.
/// Tek bir kalıcı "adb shell" döngüsü kullanır (her saniye yeni süreç açmaz).
/// </summary>
public sealed class ChargeMonitor
{
    /// <summary>Yeni ölçüm geldiğinde; cihaz yoksa ya da izleme durduysa null.</summary>
    public event Action<ChargeReading?>? Updated;

    CancellationTokenSource? _cts;
    public bool IsRunning => _cts is not null;

    const string Script =
        "d=/sys/class/power_supply/battery; while true; do " +
        "echo \"MYG $(cat $d/current_now) $(cat $d/voltage_now) $(cat $d/capacity) $(cat $d/status)\"; " +
        "sleep 1; done";

    public void Start()
    {
        if (_cts is not null || !UsbLink.HasAdb) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => LoopAsync(ct));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        Updated?.Invoke(null);
    }

    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var serial = await FindUsbDeviceAsync(ct);
                if (serial is not null) await StreamAsync(serial, ct);
            }
            catch (OperationCanceledException) { break; }
            catch { /* adb düştü / cihaz çıkarıldı: tekrar dene */ }

            Updated?.Invoke(null);
            try { await Task.Delay(3000, ct); } catch { break; }
        }
    }

    /// <summary>adb'nin gördüğü ilk USB cihazı (ip:port biçimli kablosuz bağlantılar hariç).</summary>
    static async Task<string?> FindUsbDeviceAsync(CancellationToken ct)
    {
        var output = await UsbLink.Adb(ct, "devices");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('\t');
            if (parts.Length == 2 && parts[1] == "device" && !parts[0].Contains(':')) return parts[0];
        }
        return null;
    }

    async Task StreamAsync(string serial, CancellationToken ct)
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
            if (r is not null) Updated?.Invoke(r);
        }
    }

    static ChargeReading? Parse(string serial, string line)
    {
        var t = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length < 5 || t[0] != "MYG") return null;
        if (!double.TryParse(t[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var cur)) return null;
        if (!double.TryParse(t[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var volt)) return null;
        int.TryParse(t[3], out var pct);

        // Üreticiye göre birim (µA/mA, µV/mV) ve işaret değişiyor
        cur = Math.Abs(cur);
        var amps = cur < 20_000 ? cur / 1_000.0 : cur / 1_000_000.0;
        var volts = volt < 100_000 ? volt / 1_000.0 : volt / 1_000_000.0;
        var status = string.Join(' ', t.Skip(4));
        return new ChargeReading(serial, amps * volts, pct, status);
    }
}
