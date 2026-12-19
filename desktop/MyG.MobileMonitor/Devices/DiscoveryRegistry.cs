namespace MyG.MobileMonitor.Devices;

public enum DiscoverySource { Usb }

public enum DiscoveredState
{
    /// <summary>Tablette "USB hata ayıklamaya izin ver" onayı bekleniyor.</summary>
    Unauthorized,
    /// <summary>adb cihazı görüyor ama hazır değil (offline, recovery vb.).</summary>
    NotReady,
    /// <summary>Hiçbir profile bağlı değil: kullanıcı onayıyla eşleştirilebilir.</summary>
    NotPaired,
    /// <summary>Eşleşmiş profile bağlı, otomatik başlatılmıyor: kullanıcı "Bağlan" diyebilir.</summary>
    KnownManual,
    /// <summary>Eşleşmiş profile bağlı ama mod/izin nedeniyle bağlanamaz (ör. mod seçilmedi).</summary>
    KnownBlocked,
}

/// <summary>adb'nin tek satırı: seri, durum ("device", "unauthorized", "offline"…), model (okunabildiyse).</summary>
public sealed record AdbScanEntry(string Serial, string AdbState, string? Model);

/// <summary>Keşif listesindeki cihaz. Eşleşmiş listeden ayrıdır; kimlik değildir, yalnızca o anki USB görünümüdür.</summary>
public sealed record DiscoveredDevice(string Serial, DiscoverySource Source, string Model, DiscoveredState State,
    string? LinkedName, string Note, DateTimeOffset FirstSeenUtc)
{
    public string Title => LinkedName is { Length: > 0 } n && n != Model ? $"{n} · {Model}" : Model;

    public string StatusText => State switch
    {
        DiscoveredState.Unauthorized => "USB · Tablette \"USB hata ayıklamaya izin ver\" onayı bekleniyor",
        DiscoveredState.NotReady => $"USB · Hazır değil ({Note})",
        DiscoveredState.NotPaired => "USB · Eşleşmemiş cihaz",
        DiscoveredState.KnownManual => $"USB · Eşleşmiş, {Note}",
        DiscoveredState.KnownBlocked => $"USB · Eşleşmiş, {Note} · Ayarlar'dan değiştirin",
        _ => "USB",
    };

    public bool CanPair => State == DiscoveredState.NotPaired;
    public bool CanConnect => State == DiscoveredState.KnownManual;
    public bool HasAction => CanPair || CanConnect;
    public string ActionText => CanPair ? "Eşleştir" : "Bağlan";
}

/// <summary>
/// Keşif listesini üretir. Otomatik bağlanan bilinen cihazlar burada gösterilmez (eşleşmiş listede durur).
/// Keşif hiçbir zaman eşleştirme veya kurulum başlatmaz.
/// </summary>
public sealed class DiscoveryRegistry(TimeProvider? time = null)
{
    readonly TimeProvider _time = time ?? TimeProvider.System;
    readonly object _gate = new();
    readonly Dictionary<string, DateTimeOffset> _firstSeen = new(StringComparer.Ordinal);

    public IReadOnlyList<DiscoveredDevice> Update(IReadOnlyList<AdbScanEntry> scan, Func<string, UsbDecision> decide)
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            var present = scan.Select(s => s.Serial).ToHashSet(StringComparer.Ordinal);
            foreach (var k in _firstSeen.Keys.Where(k => !present.Contains(k)).ToList()) _firstSeen.Remove(k);

            var list = new List<DiscoveredDevice>();
            foreach (var s in scan)
            {
                if (!_firstSeen.TryGetValue(s.Serial, out var first)) _firstSeen[s.Serial] = first = now;
                var model = string.IsNullOrWhiteSpace(s.Model) ? s.Serial : s.Model!;
                if (s.AdbState != "device")
                {
                    var st = s.AdbState == "unauthorized" ? DiscoveredState.Unauthorized : DiscoveredState.NotReady;
                    list.Add(new(s.Serial, DiscoverySource.Usb, model, st, null, s.AdbState, first));
                    continue;
                }
                var d = decide(s.Serial);
                switch (d.Trust)
                {
                    case UsbTrust.KnownAuto: continue;
                    case UsbTrust.KnownManual:
                        list.Add(new(s.Serial, DiscoverySource.Usb, model,
                            d.CanConnect ? DiscoveredState.KnownManual : DiscoveredState.KnownBlocked, d.DeviceName, d.Reason, first));
                        break;
                    default:
                        list.Add(new(s.Serial, DiscoverySource.Usb, model, DiscoveredState.NotPaired, null, "", first));
                        break;
                }
            }
            return list.OrderBy(x => x.FirstSeenUtc).ThenBy(x => x.Serial, StringComparer.Ordinal).ToList();
        }
    }
}
