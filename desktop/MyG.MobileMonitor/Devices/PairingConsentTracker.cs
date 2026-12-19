namespace MyG.MobileMonitor.Devices;

/// <summary>
/// Kullanıcının PC'de başlattığı eşleştirme penceresi (PIN girme, QR gösterme, USB cihazını onaylama).
/// Motorda eşleşme her zaman PC tarafında bir kullanıcı eylemi gerektirir; bu pencere açıkken motorda
/// yeni beliren cihazlar o eylemin sonucu sayılır ve yalnızca onlar Monitör olarak kurulur.
/// Pencere dışında beliren cihazlar hiçbir zaman otomatik yapılandırılmaz.
/// </summary>
public sealed class PairingConsentTracker
{
    readonly TimeProvider _time;
    readonly object _gate = new();
    HashSet<string>? _baseline;
    DateTimeOffset _expiresUtc;

    public PairingConsentTracker(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public bool IsOpen
    {
        get { lock (_gate) return _baseline is not null && _time.GetUtcNow() < _expiresUtc; }
    }

    /// <summary>Pencereyi açar ya da süresini uzatır. Açık pencerenin başlangıç listesi korunur.</summary>
    public void Begin(IEnumerable<string> knownDeviceIds, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_baseline is null || now >= _expiresUtc)
                _baseline = new HashSet<string>(knownDeviceIds, StringComparer.Ordinal);
            var expires = now + duration;
            if (expires > _expiresUtc) _expiresUtc = expires;
        }
    }

    /// <summary>Pencere açıkken başlangıç listesinde olmayan cihazları bir kez döndürür.</summary>
    public IReadOnlyList<string> TakeNewlyPaired(IEnumerable<string> currentDeviceIds)
    {
        lock (_gate)
        {
            if (_baseline is null) return [];
            if (_time.GetUtcNow() >= _expiresUtc) { _baseline = null; return []; }
            var fresh = currentDeviceIds.Where(id => !string.IsNullOrEmpty(id) && !_baseline.Contains(id)).Distinct().ToList();
            _baseline.UnionWith(fresh);
            return fresh;
        }
    }

    public void Cancel()
    {
        lock (_gate) { _baseline = null; _expiresUtc = default; }
    }
}
