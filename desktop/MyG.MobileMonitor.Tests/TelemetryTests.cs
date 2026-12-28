using MyG.MobileMonitor.Deck;
using MyG.MobileMonitor.Deck.Telemetry;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class TelemetryTests
{
    sealed class FakeSource(params string[] ids) : ITelemetrySource
    {
        public double Value;
        public bool Fail;
        public int Resets, Samples;
        public IReadOnlyList<string> Metrics { get; } = ids;
        public IEnumerable<MetricSample> Sample()
        {
            Samples++;
            if (Fail) throw new InvalidOperationException("sürücü");
            return Metrics.Select(id => MetricSample.Ok(id, Value));
        }
        public void Reset() => Resets++;
    }

    static TelemetryCollector Manual(params ITelemetrySource[] s) => new(s, interval: Timeout.InfiniteTimeSpan, historySize: 3);

    [Fact]
    public void One_sample_per_tick_is_shared_and_history_is_bounded()
    {
        var src = new FakeSource(TelemetryMetrics.CpuUsage);
        using var c = Manual(src);
        int events = 0;
        c.Sampled += _ => events++;
        for (int i = 1; i <= 5; i++) { src.Value = i; c.SampleNow(); }
        Assert.Equal(5, src.Samples);   // kaç abone olursa olsun tik başına bir örnek
        Assert.Equal(5, events);
        var (cur, hist) = c.Snapshot([TelemetryMetrics.CpuUsage]).Single();
        Assert.Equal(5, cur.Value);
        Assert.Equal(new double?[] { 3, 4, 5 }, hist);
    }

    [Fact]
    public void Failing_source_reports_unavailable_without_stopping_others()
    {
        var bad = new FakeSource(TelemetryMetrics.GpuUsage) { Fail = true };
        var good = new FakeSource(TelemetryMetrics.RamUsage) { Value = 40 };
        using var c = Manual(bad, good);
        c.SampleNow();
        var s = c.Snapshot([TelemetryMetrics.GpuUsage, TelemetryMetrics.RamUsage, TelemetryMetrics.NetUp]);
        Assert.Equal(TelemetryStatus.Unavailable, s[0].Current.Status);
        Assert.Equal(40, s[1].Current.Value);
        Assert.Equal(TelemetryStatus.Unavailable, s[2].Current.Status);   // hiçbir kaynak sağlamıyor
    }

    [Fact]
    public void Demand_is_reference_counted_and_stop_resets_state()
    {
        var src = new FakeSource(TelemetryMetrics.CpuUsage) { Value = 7 };
        using var c = Manual(src);
        c.AddDemand(); c.AddDemand();
        c.SampleNow();
        c.RemoveDemand();
        Assert.True(c.IsRunning);
        c.RemoveDemand();
        Assert.False(c.IsRunning);
        Assert.Equal(1, src.Resets);
        Assert.Equal(TelemetryStatus.Pending, c.Snapshot([TelemetryMetrics.CpuUsage]).Single().Current.Status);
        c.RemoveDemand();   // fazladan çağrı sayacı eksiye düşürmez
        Assert.False(c.IsRunning);
    }

    [Fact]
    public void Every_widget_type_maps_to_known_metrics()
    {
        foreach (var t in DeckWidgetTypes.All)
        {
            var ids = TelemetryMetrics.ForWidget(t);
            Assert.Equal(DeckWidgetTypes.Local.Contains(t), ids.Count == 0);
            Assert.All(ids, id => Assert.True(TelemetryMetrics.IsKnown(id)));
        }
    }

    [Fact]
    public void Windows_sources_return_real_values_or_unavailable()
    {
        using var dir = new TempDir();
        var sources = WindowsTelemetrySources.Create(new MyG.MobileMonitor.Deck.Commands.AudioMixer(new MyG.MobileMonitor.Deck.Commands.WindowsAudioSessions(), dir.File("m.json")),
            new MyG.MobileMonitor.Deck.Commands.DeckOutputs(new MyG.MobileMonitor.Audio.WindowsAudioDevices(), dir.File("o.json")));
        foreach (var s in sources) _ = s.Sample().ToList();   // fark tabanlı sayaçları hazırla
        Thread.Sleep(300);
        var all = sources.SelectMany(s => s.Sample()).ToList();
        Assert.Equal(TelemetryMetrics.All.OrderBy(x => x), all.Select(m => m.Id).OrderBy(x => x));
        foreach (var m in all)
        {
            Assert.Contains(m.Status, new[] { TelemetryStatus.Ok, TelemetryStatus.Pending, TelemetryStatus.Unavailable });
            Assert.Equal(m.Status == TelemetryStatus.Ok, m.Value is not null);
            if (m.Value is { } v) Assert.True(v >= 0 && (TelemetryMetrics.UnitOf(m.Id) != "%" || v <= 100), $"{m.Id}={v}");
        }
        Assert.Equal(TelemetryStatus.Ok, all.Single(m => m.Id == TelemetryMetrics.CpuUsage).Status);
        Assert.True(all.Single(m => m.Id == TelemetryMetrics.RamTotal).Value > 0);
        Assert.Equal(TelemetryStatus.Unavailable, all.Single(m => m.Id == TelemetryMetrics.CpuTemperature).Status);   // sahte sıcaklık yok
        foreach (var s in sources) (s as IDisposable)?.Dispose();
    }
}
