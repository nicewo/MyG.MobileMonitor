using System.Text;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Services;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class ChargeBoardTests
{
    sealed class Clock : TimeProvider
    {
        long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(int seconds) => _ticks += seconds * TimeSpan.TicksPerSecond;
    }

    readonly Clock _clock = new();
    readonly ChargeBoard _board;
    public ChargeBoardTests() => _board = new ChargeBoard(_clock);

    static ChargeReport App(int ma = 2000, int mv = 4000, int level = 80, bool plugged = true, string status = "charging", string model = "SM-T500") =>
        new(ma, mv, level, plugged, status, model);
    static ChargeReading Adb(string serial, int percent = 80, string model = "SM-T500") => new(serial, model, 5, percent, "Charging", "CDP", 1500);

    static ChargeReport Parse(string payload)
    {
        var json = """{"version":1,"messageId":"12345678-abcd","type":"charge.report","timestampUtc":"2026-12-27T10:00:00Z","payload":""" + payload + "}";
        return DeckCodec.ReadPayload<ChargeReport>(DeckCodec.Decode(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Report_message_is_parsed()
    {
        var r = Parse("""{"ma":-450,"mv":3900,"level":55,"plugged":false,"status":"not_charging","model":"Pixel 7"}""");
        Assert.Equal(new ChargeReport(-450, 3900, 55, false, "not_charging", "Pixel 7"), r);
        Assert.True(r.IsValid());
    }

    [Theory]
    [InlineData("""{"ma":1,"mv":3900,"level":55,"plugged":false,"status":"full"}""")]
    [InlineData("""{"ma":1,"mv":3900,"level":55,"plugged":false,"status":"full","model":null}""")]
    [InlineData("""{"ma":"yüksek","mv":3900,"level":55,"plugged":false,"status":"full","model":"x"}""")]
    [InlineData("""{"ma":1,"mv":3900,"level":55,"plugged":false,"status":"full","model":"x","deviceId":"M"}""")]
    public void Malformed_report_is_rejected(string payload) => Assert.Throws<DeckProtocolException>(() => Parse(payload));

    [Fact]
    public void Limits_are_inclusive()
    {
        Assert.True(App(ma: 15000, mv: 2500, level: 0).IsValid());
        Assert.True(App(ma: -15000, mv: 5000, level: 100, model: new string('m', 64)).IsValid());
        foreach (var bad in new[]
        {
            App(ma: 15001), App(ma: -15001), App(ma: int.MinValue), App(mv: 2499), App(mv: 5001), App(level: -1), App(level: 101),
            App(status: "Charging"), App(status: ""), App(model: new string('m', 65)), App(model: " "), App(model: "a\nb"),
        }) Assert.False(bad.IsValid(), bad.ToString());
    }

    [Fact]
    public void Reports_every_two_seconds_never_hit_the_rate_limit()
    {
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        var rate = new DeckRateLimiter(time);
        for (int i = 0; i < 1000; i++)
        {
            Assert.True(rate.TryTake(DeckRateLimiter.CostOf(DeckMessageTypes.ChargeReport)));
            time.Now = time.Now.AddSeconds(2);
        }
    }

    [Fact]
    public void App_report_works_without_adb()
    {
        _board.Report("D", App());
        var r = Assert.Single(_board.Snapshot());
        Assert.Equal(("SM-T500", 8.0, 80, "-", "⚡ 8,0 W"), (r.Model, r.Watts, r.Percent, r.Port, r.StateText));
    }

    [Fact]
    public void Same_device_from_both_sources_is_one_row_with_app_values_and_adb_port()
    {
        _board.SetAdb(Adb("R52", 79, "sm-t500"));
        _board.Report("D", App());
        var r = Assert.Single(_board.Snapshot());
        Assert.Equal(("D", 8.0, 80, "CDP", 1500), (r.Serial, r.Watts, r.Percent, r.Port, r.InputmA));

        _board.RemoveReport("D");                               // rapor kesilince adb satırı geri gelir
        Assert.Equal("R52", Assert.Single(_board.Snapshot()).Serial);
    }

    [Fact]
    public void Two_devices_of_the_same_model_are_both_shown()
    {
        _board.Report("A", App());
        _board.Report("B", App());
        Assert.Equal(["A", "B"], _board.Snapshot().Select(r => r.Serial));

        _board.SetAdb(Adb("R1"));                               // kabloları takıldı: satır eklenmez
        _board.SetAdb(Adb("R2"));
        Assert.Equal(["A", "B"], _board.Snapshot().Select(r => r.Serial));

        _board.RemoveReport("B");
        Assert.Equal(["A", "R2"], _board.Snapshot().Select(r => r.Serial));
    }

    [Fact]
    public void Same_model_with_a_different_level_is_another_device()
    {
        _board.Report("A", App(level: 80));
        _board.SetAdb(Adb("R1", 40));
        Assert.Equal(["A", "R1"], _board.Snapshot().Select(r => r.Serial));
        Assert.Equal("-", _board.Snapshot()[0].Port);
    }

    [Fact]
    public void Row_disappears_after_eight_seconds_without_a_report()
    {
        _board.Report("A", App());
        _clock.Advance(6);
        _board.Report("B", App());
        Assert.False(_board.Expire());
        _clock.Advance(2);
        Assert.True(_board.Expire());
        Assert.Equal("B", Assert.Single(_board.Snapshot()).Serial);
    }

    [Fact]
    public void Open_background_session_extends_the_timeout_even_for_the_last_foreground_report()
    {
        _board.Report("A", App());                              // mod oturumundan; ardından uygulama arka plana geçti
        _board.SetBackground("A", true);
        for (int i = 0; i < 4; i++)
        {
            _clock.Advance(15);                                 // ekran kapalı, fişte
            Assert.False(_board.Expire());
            _board.Report("A", App());
        }
        _clock.Advance(39);
        Assert.False(_board.Expire());
        _clock.Advance(1);
        Assert.True(_board.Expire());
        Assert.Empty(_board.Snapshot());
    }

    [Fact]
    public void Closing_the_background_session_returns_to_the_short_timeout_without_dropping_the_row()
    {
        _board.SetBackground("A", true);
        _board.Report("A", App());
        _clock.Advance(14);
        _board.SetBackground("A", false);
        Assert.False(_board.Expire());
        _clock.Advance(8);
        Assert.True(_board.Expire());
    }

    [Theory]
    [InlineData(-450, false, "discharging", "-1,8 W")]
    [InlineData(-450, true, "discharging", "▼ 1,8 W")]
    [InlineData(-450, true, "charging", "▼ 1,8 W")]
    [InlineData(10, true, "not_charging", "🔌 USB'den besleniyor")]
    [InlineData(0, true, "full", "⚡ Dolu")]
    public void State_text(int ma, bool plugged, string status, string text)
    {
        _board.Report("A", App(ma, plugged: plugged, status: status));
        Assert.Equal(text, _board.Snapshot()[0].StateText);
    }

    [Fact]
    public void Monitor_ignores_reports_while_off()
    {
        var monitor = new ChargeMonitor();
        int updates = 0;
        monitor.Updated += _ => updates++;
        monitor.Report("D", App());
        monitor.ReportLost("D");
        Assert.Equal(0, updates);
    }
}
