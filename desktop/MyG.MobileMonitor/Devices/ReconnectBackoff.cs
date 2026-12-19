namespace MyG.MobileMonitor.Devices;

/// <summary>
/// Cihaz başına sınırlı yeniden deneme: 5 sn, 15 sn, 30 sn, 1 dk, 2 dk; <see cref="MaxFailures"/> başarısızlıktan
/// sonra kullanıcı yenileyene ya da cihaz yeniden takılana kadar denenmez. Böylece bozuk bir kurulum
/// (tethering açılmıyor, APK kurulmuyor) her 3 sn'de tabletin ekranını kurcalamaz.
/// </summary>
public sealed class ReconnectBackoff(TimeProvider? time = null)
{
    public static readonly TimeSpan[] Delays =
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)];
    public const int MaxFailures = 6;

    readonly TimeProvider _time = time ?? TimeProvider.System;
    readonly object _gate = new();
    readonly Dictionary<string, (int Failures, DateTimeOffset Next)> _state = new(StringComparer.Ordinal);

    public bool CanAttempt(string key, out TimeSpan wait)
    {
        lock (_gate)
        {
            wait = TimeSpan.Zero;
            if (!_state.TryGetValue(key, out var s)) return true;
            if (s.Failures >= MaxFailures) { wait = Timeout.InfiniteTimeSpan; return false; }
            var left = s.Next - _time.GetUtcNow();
            if (left <= TimeSpan.Zero) return true;
            wait = left;
            return false;
        }
    }

    public bool IsExhausted(string key)
    {
        lock (_gate) return _state.TryGetValue(key, out var s) && s.Failures >= MaxFailures;
    }

    public int Failures(string key)
    {
        lock (_gate) return _state.TryGetValue(key, out var s) ? s.Failures : 0;
    }

    public void Failure(string key)
    {
        lock (_gate)
        {
            var f = (_state.TryGetValue(key, out var s) ? s.Failures : 0) + 1;
            _state[key] = (f, _time.GetUtcNow() + Delays[Math.Min(f, Delays.Length) - 1]);
        }
    }

    public void Reset(string key) { lock (_gate) _state.Remove(key); }

    public void Clear() { lock (_gate) _state.Clear(); }

    /// <summary>Artık görülmeyen (çıkarılan) cihazların sayacını sıfırlar: yeniden takılınca baştan denenir.</summary>
    public void RetainOnly(IReadOnlySet<string> keys)
    {
        lock (_gate)
            foreach (var k in _state.Keys.Where(k => !keys.Contains(k)).ToList()) _state.Remove(k);
    }
}
