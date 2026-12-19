namespace MyG.MobileMonitor.Deck.Protocol;

/// <summary>
/// Bağlantı başına token bucket. Kısa patlamalara (<see cref="Capacity"/>) izin verir, uzun vadede saniyede
/// <see cref="RefillPerSecond"/> mesaj. Ağır istekler (ör. profile.update) daha fazla jeton harcar.
/// Art arda <see cref="MaxStrikes"/> red, bağlantının kapatılması gerektiğini bildirir.
/// </summary>
public sealed class DeckRateLimiter(TimeProvider time, double capacity = 20, double refillPerSecond = 10, int maxStrikes = 20)
{
    public double Capacity { get; } = capacity;
    public double RefillPerSecond { get; } = refillPerSecond;
    public int MaxStrikes { get; } = maxStrikes;

    double _tokens = capacity;
    DateTimeOffset _last = time.GetUtcNow();
    int _strikes;

    /// <summary>Art arda red sınırı aşıldı; bağlantı kapatılmalı.</summary>
    public bool ShouldDisconnect => _strikes >= MaxStrikes;

    public static double CostOf(string type) => type switch
    {
        DeckMessageTypes.ProfileUpdate => 5,
        DeckMessageTypes.ProfileList or DeckMessageTypes.ProfileGet or DeckMessageTypes.TelemetrySubscribe => 2,
        _ => 1,
    };

    public bool TryTake(double cost)
    {
        var now = time.GetUtcNow();
        var elapsed = (now - _last).TotalSeconds;
        if (elapsed > 0) _tokens = Math.Min(Capacity, _tokens + elapsed * RefillPerSecond);
        _last = now;
        if (_tokens >= cost) { _tokens -= cost; _strikes = 0; return true; }
        _strikes++;
        return false;
    }

    /// <summary>Sınır aşılırsa <c>rate_limited</c> hatası fırlatır.</summary>
    public void Take(DeckEnvelope e)
    {
        if (!TryTake(CostOf(e.Type)))
            throw new DeckProtocolException(DeckErrorCodes.RateLimited, "Çok fazla istek; biraz bekleyin.", e.MessageId);
    }
}
