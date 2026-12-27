using MyG.MobileMonitor.Deck.Protocol;

namespace MyG.MobileMonitor.Services;

/// <summary>
/// Şarj göstergesinin satırları: uygulama raporları (cihaz kimliğiyle) ve adb okumaları (seri numarasıyla). İki kaynakta
/// ortak kimlik yoktur; aynı cihaz model adı ve yakın pil yüzdesiyle eşlenir. Eşlenen satırda ölçüm rapordan, port türü
/// adb'den gelir. Eş zamanlı kullanımda çağıran kilitler. Yalnız bellekte tutulur.
/// </summary>
public sealed class ChargeBoard(TimeProvider? time = null)
{
    public static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(8);
    /// <summary>Arka plan oturumu açıkken: rapor 5 sn'de, ekran kapalıyken 15 sn'de bir gelir; tek kayıp rapor satırı silmez.</summary>
    public static readonly TimeSpan BackgroundReportTimeout = TimeSpan.FromSeconds(40);
    /// <summary>Raporla adb arasındaki gecikme ve yuvarlama payı; fark büyükse aynı modelden iki ayrı cihazdır.</summary>
    const int MaxLevelGap = 5;

    readonly TimeProvider _time = time ?? TimeProvider.System;
    readonly Dictionary<string, (ChargeReading Reading, long At)> _reports = new();
    readonly Dictionary<string, ChargeReading> _adb = new();
    readonly HashSet<string> _background = new();

    public void Report(string deviceId, ChargeReport r) => _reports[deviceId] = (ToReading(deviceId, r), _time.GetTimestamp());
    public bool RemoveReport(string deviceId) => _reports.Remove(deviceId);

    /// <summary>
    /// Zaman aşımı son raporun yoluna değil, arka plan oturumunun açık olmasına bağlıdır: uygulama arka plana geçince
    /// son rapor mod oturumundandır ve servis birkaç saniye sonra devralır.
    /// </summary>
    public void SetBackground(string deviceId, bool open)
    {
        if (open) { _background.Add(deviceId); return; }
        // Kısa süreye dönülürken eski rapor hemen düşmesin; mod oturumu devralana kadar baştan sayılır
        if (_background.Remove(deviceId) && _reports.TryGetValue(deviceId, out var r)) _reports[deviceId] = (r.Reading, _time.GetTimestamp());
    }

    public void SetAdb(ChargeReading r) => _adb[r.Serial] = r;
    public bool RemoveAdb(string serial) => _adb.Remove(serial);
    /// <summary>Satırları siler; açık oturum bilgisi kalır.</summary>
    public void Clear() { _reports.Clear(); _adb.Clear(); }

    /// <summary>Süresi dolan raporları siler; satır silindiyse true.</summary>
    public bool Expire()
    {
        var old = _reports.Where(p => _time.GetElapsedTime(p.Value.At) >= (_background.Contains(p.Key) ? BackgroundReportTimeout : ReportTimeout)).Select(p => p.Key).ToList();
        foreach (var id in old) _reports.Remove(id);
        return old.Count > 0;
    }

    public IReadOnlyList<ChargeReading> Snapshot()
    {
        var reports = _reports.ToDictionary(p => p.Key, p => p.Value.Reading);
        var adb = new Dictionary<string, ChargeReading>(_adb);
        // En yakın yüzdeler önce eşlenir; eşitlikte sıra sabittir ki satırlar okumalar arasında yer değiştirmesin
        var pairs = (from r in _reports.Values.Select(v => v.Reading)
                     from a in _adb.Values
                     where ModelKey(r.Model) == ModelKey(a.Model)
                     let gap = Math.Abs(r.Percent - a.Percent)
                     where gap <= MaxLevelGap
                     orderby gap, r.Serial, a.Serial
                     select (Report: r, Adb: a)).ToList();
        var paired = new HashSet<string>();
        foreach (var (r, a) in pairs)
        {
            if (paired.Contains(r.Serial) || !adb.Remove(a.Serial)) continue;
            paired.Add(r.Serial);
            reports[r.Serial] = r with { Port = a.Port, InputmA = a.InputmA };
        }
        return reports.Values.Concat(adb.Values).OrderBy(r => r.Model, StringComparer.Ordinal).ThenBy(r => r.Serial, StringComparer.Ordinal).ToList();
    }

    /// <summary>adb okuması boşlukları '_' ile taşır; modeldeki gerçek '_' de boşluğa döner.</summary>
    static string ModelKey(string model) => model.Replace('_', ' ').Trim().ToUpperInvariant();

    static ChargeReading ToReading(string deviceId, ChargeReport r) => new(deviceId, r.Model.Trim(),
        Math.Abs(r.Ma / 1000.0 * (r.Mv / 1000.0)), r.Level,
        r.Status switch
        {
            // Şarj "açık" ama akım bataryadan çıkıyor: port tüketime yetmiyor
            ChargeReport.Charging => r.Ma < 0 ? "Discharging" : "Charging",
            ChargeReport.Full => "Full",
            ChargeReport.Discharging => "Discharging",
            _ => "Not charging",
        }, Plugged: r.Plugged);
}
