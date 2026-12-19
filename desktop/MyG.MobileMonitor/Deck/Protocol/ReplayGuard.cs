namespace MyG.MobileMonitor.Deck.Protocol;

/// <summary>
/// Bağlantı başına tekrar koruması. TLS kayıt katmanı şifreli mesajın başka oturuma taşınmasını zaten engeller;
/// bu sınıf aynı oturumda aynı messageId'nin ikinci kez işlenmesini ve saatine göre bayat mesajları reddeder.
/// Cihaz saati yanlış olabileceği için mutlak saat değil, <c>session.hello</c>'da ölçülen sapmaya göre kayma kontrol edilir.
/// Bellek sınırlıdır: en son <see cref="Capacity"/> kimlik tutulur.
/// </summary>
public sealed class ReplayGuard(TimeProvider time, int capacity = 4096, TimeSpan? maxDrift = null)
{
    public int Capacity { get; } = capacity;
    readonly TimeSpan _maxDrift = maxDrift ?? TimeSpan.FromMinutes(2);
    readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    readonly Queue<string> _order = new();
    TimeSpan? _offset;

    /// <summary>session.hello zaman damgasıyla istemci saatinin sunucuya göre sapmasını sabitler.</summary>
    public void Anchor(DateTimeOffset clientTimestamp) => _offset = time.GetUtcNow() - clientTimestamp;

    public void Check(DeckEnvelope e)
    {
        if (_offset is { } off)
        {
            var drift = (e.TimestampUtc + off) - time.GetUtcNow();
            if (drift.Duration() > _maxDrift)
                throw new DeckProtocolException(DeckErrorCodes.Replay, "Mesaj zamanı oturum saatiyle uyuşmuyor.", e.MessageId);
        }
        if (!_seen.Add(e.MessageId))
            throw new DeckProtocolException(DeckErrorCodes.Replay, "Bu messageId zaten işlendi.", e.MessageId);
        _order.Enqueue(e.MessageId);
        if (_order.Count > Capacity) _seen.Remove(_order.Dequeue());
    }
}
