using MyG.MobileMonitor.Deck.Protocol;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class DeckRateLimiterTests
{
    readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Burst_is_allowed_then_refills_over_time()
    {
        var r = new DeckRateLimiter(_time, capacity: 5, refillPerSecond: 2);
        for (int i = 0; i < 5; i++) Assert.True(r.TryTake(1));
        Assert.False(r.TryTake(1));
        _time.Now += TimeSpan.FromMilliseconds(500);      // 1 jeton
        Assert.True(r.TryTake(1));
        Assert.False(r.TryTake(1));
        _time.Now += TimeSpan.FromHours(1);               // kapasiteyi aşmaz
        for (int i = 0; i < 5; i++) Assert.True(r.TryTake(1));
        Assert.False(r.TryTake(1));
    }

    [Fact]
    public void Heavy_requests_cost_more_and_raise_rate_limited()
    {
        var r = new DeckRateLimiter(_time, capacity: 10, refillPerSecond: 1);
        DeckEnvelope Upd() => new() { Version = 1, MessageId = Guid.NewGuid().ToString(), Type = DeckMessageTypes.ProfileUpdate, TimestampUtc = _time.Now };
        r.Take(Upd());
        r.Take(Upd());
        Assert.Equal(DeckErrorCodes.RateLimited, Assert.Throws<DeckProtocolException>(() => r.Take(Upd())).Code);
    }

    [Fact]
    public void Consecutive_rejections_request_disconnect_and_success_resets()
    {
        var r = new DeckRateLimiter(_time, capacity: 1, refillPerSecond: 1, maxStrikes: 3);
        Assert.True(r.TryTake(1));
        Assert.False(r.TryTake(1));
        Assert.False(r.TryTake(1));
        Assert.False(r.ShouldDisconnect);
        _time.Now += TimeSpan.FromSeconds(1);
        Assert.True(r.TryTake(1));                        // başarı sayacı sıfırlar
        for (int i = 0; i < 3; i++) Assert.False(r.TryTake(1));
        Assert.True(r.ShouldDisconnect);
    }
}
