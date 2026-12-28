namespace MyG.MobileMonitor.Deck.Telemetry;

public static class TelemetryStatus
{
    /// <summary>Değer geçerli.</summary>
    public const string Ok = "ok";
    /// <summary>Kaynak var ama henüz ölçüm yok (ör. fark tabanlı sayaçların ilk örneği).</summary>
    public const string Pending = "pending";
    /// <summary>Bu PC'de kaynak yok ya da okunamadı. İstemci sahte değer göstermez.</summary>
    public const string Unavailable = "unavailable";
}

/// <summary>Ölçülen değerlerin kimlikleri ve birimleri. Liste dışı kimliğe abone olunamaz.</summary>
public static class TelemetryMetrics
{
    public const string CpuUsage = "cpu.usage", CpuTemperature = "cpu.temperature";
    public const string RamUsage = "ram.usage", RamUsed = "ram.used", RamTotal = "ram.total";
    public const string GpuUsage = "gpu.usage", GpuMemoryUsed = "gpu.memoryUsed", GpuTemperature = "gpu.temperature";
    public const string DiskActivity = "disk.activity", DiskRead = "disk.read", DiskWrite = "disk.write";
    public const string NetDown = "net.down", NetUp = "net.up";
    public const string Volume = "audio.volume", VolumeMuted = "audio.muted", MicMuted = "mic.muted", AudioApps = "audio.apps", AudioOutputs = "audio.outputs", AudioTablet = "audio.tablet", Brightness = "display.brightness";
    public const string BatteryLevel = "battery.level", BatteryCharging = "battery.charging", Uptime = "system.uptime";
    public const string StorageUsed = "storage.used", StorageFree = "storage.free", TopProcess = "process.top";
    public const string MediaPlaying = "media.playing", MediaTitle = "media.title", MediaArtist = "media.artist", MediaPosition = "media.position", MediaDuration = "media.duration";

    static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        [CpuUsage] = "%", [CpuTemperature] = "°C",
        [RamUsage] = "%", [RamUsed] = "B", [RamTotal] = "B",
        [GpuUsage] = "%", [GpuMemoryUsed] = "B", [GpuTemperature] = "°C",
        [DiskActivity] = "%", [DiskRead] = "B/s", [DiskWrite] = "B/s",
        [NetDown] = "B/s", [NetUp] = "B/s",
        [Volume] = "%", [VolumeMuted] = "", [MicMuted] = "", [AudioApps] = "", [AudioOutputs] = "", [AudioTablet] = "", [Brightness] = "%",
        [BatteryLevel] = "%", [BatteryCharging] = "", [Uptime] = "s", [StorageUsed] = "%", [StorageFree] = "B", [TopProcess] = "%",
        [MediaPlaying] = "", [MediaTitle] = "", [MediaArtist] = "", [MediaPosition] = "s", [MediaDuration] = "s",
    };

    public static IReadOnlyCollection<string> All => Units.Keys;
    public static bool IsKnown(string id) => Units.ContainsKey(id);
    public static string UnitOf(string id) => Units[id];

    /// <summary>Widget tipinin ihtiyaç duyduğu ölçümler (istemci yalnız görünür widget'larınkine abone olur).</summary>
    public static IReadOnlyList<string> ForWidget(string widgetType) => widgetType switch
    {
        DeckWidgetTypes.Cpu => [CpuUsage],
        DeckWidgetTypes.Ram => [RamUsage, RamUsed, RamTotal],
        DeckWidgetTypes.Gpu => [GpuUsage, GpuMemoryUsed],
        DeckWidgetTypes.Disk => [DiskActivity, DiskRead, DiskWrite],
        DeckWidgetTypes.Network => [NetDown, NetUp],
        DeckWidgetTypes.Temperature => [CpuTemperature, GpuTemperature],
        DeckWidgetTypes.Storage => [StorageUsed, StorageFree],
        DeckWidgetTypes.Battery => [BatteryLevel, BatteryCharging],
        DeckWidgetTypes.Uptime => [Uptime],
        DeckWidgetTypes.Process => [TopProcess],
        DeckWidgetTypes.Volume => [Volume, VolumeMuted],
        DeckWidgetTypes.Mic => [MicMuted],
        DeckWidgetTypes.Mixer => [AudioApps],
        DeckWidgetTypes.Outputs => [AudioOutputs, AudioTablet],
        DeckWidgetTypes.Brightness => [Brightness],
        DeckWidgetTypes.Media => [MediaPlaying, MediaTitle, MediaArtist, MediaPosition, MediaDuration],
        _ => [],
    };
}

public sealed record MetricSample(string Id, string Status, double? Value, string? Text = null)
{
    public static MetricSample Ok(string id, double value, string? text = null) => new(id, TelemetryStatus.Ok, value, text);
    public static MetricSample Pending(string id) => new(id, TelemetryStatus.Pending, null);
    public static MetricSample Unavailable(string id) => new(id, TelemetryStatus.Unavailable, null);
}

/// <summary>Bir donanım kaynağı. Her tikte bir kez örneklenir; fark tabanlı sayaçlar önceki örneği kendisi tutar.</summary>
public interface ITelemetrySource
{
    IReadOnlyList<string> Metrics { get; }
    IEnumerable<MetricSample> Sample();
    /// <summary>Toplama durduğunda çağrılır; yeniden başlayınca uzun aralığın ortalaması gösterilmez.</summary>
    void Reset();
}

/// <summary>
/// Tek merkezi toplayıcı: her kaynak tik başına bir kez örneklenir ve sonuç tüm bağlantılara dağıtılır (widget başına
/// sorgu yok). Yalnız en az bir abone varken çalışır. Geçmiş ölçüm başına <see cref="HistorySize"/> örnekle sınırlıdır.
/// Kaynak hata verirse ölçümleri <c>unavailable</c> olur; toplayıcı durmaz.
/// </summary>
public sealed class TelemetryCollector : IDisposable
{
    readonly ITelemetrySource[] _sources;
    readonly HashSet<string> _provided;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly Dictionary<string, MetricSample> _current = new(StringComparer.Ordinal);
    readonly Dictionary<string, Queue<double?>> _history = new(StringComparer.Ordinal);
    int _demand;
    int _sampling;
    ITimer? _timer;

    /// <summary>Örnekleme aralığı. <see cref="Timeout.InfiniteTimeSpan"/>: zamanlayıcı yok, yalnız <see cref="SampleNow"/> (testler).</summary>
    public TimeSpan Interval { get; }
    public int HistorySize { get; }
    public bool IsRunning { get { lock (_gate) return _demand > 0; } }

    /// <summary>Her örnekleme sonunda (zamanlayıcı iş parçacığında).</summary>
    public event Action<IReadOnlyList<MetricSample>>? Sampled;

    public TelemetryCollector(IEnumerable<ITelemetrySource> sources, TimeProvider? time = null, TimeSpan? interval = null, int historySize = 60)
    {
        _sources = sources.ToArray();
        _provided = _sources.SelectMany(s => s.Metrics).ToHashSet(StringComparer.Ordinal);
        _time = time ?? TimeProvider.System;
        Interval = interval ?? TimeSpan.FromSeconds(1);
        HistorySize = historySize;
    }

    public void AddDemand()
    {
        lock (_gate)
        {
            if (_demand++ == 0 && Interval != Timeout.InfiniteTimeSpan) _timer = _time.CreateTimer(_ => SampleNow(), null, TimeSpan.Zero, Interval);
        }
    }

    public void RemoveDemand()
    {
        lock (_gate)
        {
            if (_demand == 0 || --_demand > 0) return;
            _timer?.Dispose();
            _timer = null;
            _current.Clear();
            _history.Clear();
            foreach (var s in _sources) s.Reset();
        }
    }

    public void SampleNow()
    {
        if (Interlocked.Exchange(ref _sampling, 1) == 1) return;   // önceki tik bitmeden yenisi başlamaz
        try
        {
            var all = new List<MetricSample>();
            foreach (var src in _sources)
            {
                try { all.AddRange(src.Sample()); }
                catch (Exception) { all.AddRange(src.Metrics.Select(MetricSample.Unavailable)); }
            }
            lock (_gate)
            {
                foreach (var m in all)
                {
                    _current[m.Id] = m;
                    if (!_history.TryGetValue(m.Id, out var q)) _history[m.Id] = q = new Queue<double?>(HistorySize + 1);
                    q.Enqueue(m.Value);
                    while (q.Count > HistorySize) q.Dequeue();
                }
            }
            Sampled?.Invoke(all);
        }
        finally { Volatile.Write(ref _sampling, 0); }
    }

    /// <summary>Abonelik anındaki tam durum: güncel değer + sınırlı geçmiş. Henüz ölçülmemişse <c>pending</c>, hiçbir kaynak sağlamıyorsa <c>unavailable</c>.</summary>
    public IReadOnlyList<(MetricSample Current, IReadOnlyList<double?> History)> Snapshot(IEnumerable<string> ids)
    {
        lock (_gate)
            return ids.Select(id => (
                _current.TryGetValue(id, out var m) ? m : _provided.Contains(id) ? MetricSample.Pending(id) : MetricSample.Unavailable(id),
                _history.TryGetValue(id, out var q) ? (IReadOnlyList<double?>)q.ToList() : [])).ToList();
    }

    public void Dispose()
    {
        lock (_gate) { _timer?.Dispose(); _timer = null; _demand = 0; }
        foreach (var s in _sources) (s as IDisposable)?.Dispose();
    }
}
