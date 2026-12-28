using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Deck.Telemetry;

/// <summary>Bu PC'nin gerçek kaynakları. Sıcaklık için güvenilir ve sürücü gerektirmeyen bir Windows API'si yoktur: unavailable.</summary>
public static class WindowsTelemetrySources
{
    public static IReadOnlyList<ITelemetrySource> Create(Commands.AudioMixer mixer, Commands.DeckOutputs outputs) =>
        [new CpuSource(), new MemorySource(), new NetworkSource(), PdhSource.Create(),
         new AudioSource(mixer, outputs), new SystemStateSource(), new BrightnessSource(), new TopProcessSource(), new MediaSource(), new FixedUnavailableSource(TelemetryMetrics.CpuTemperature, TelemetryMetrics.GpuTemperature)];
}

/// <summary>CPU kullanımı: GetSystemTimes farkı (Görev Yöneticisi ile aynı temel).</summary>
public sealed partial class CpuSource : ITelemetrySource
{
    [StructLayout(LayoutKind.Sequential)] struct FileTime { public uint Low, High; public readonly ulong Value => ((ulong)High << 32) | Low; }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    (ulong Idle, ulong Total)? _prev;
    public IReadOnlyList<string> Metrics { get; } = [TelemetryMetrics.CpuUsage];

    public IEnumerable<MetricSample> Sample()
    {
        if (!GetSystemTimes(out var i, out var k, out var u)) return [MetricSample.Unavailable(TelemetryMetrics.CpuUsage)];
        var now = (Idle: i.Value, Total: k.Value + u.Value);   // çekirdek süresi boşta süreyi de içerir
        var prev = _prev;
        _prev = now;
        if (prev is not { } p || now.Total <= p.Total) return [MetricSample.Pending(TelemetryMetrics.CpuUsage)];
        double busy = 1.0 - (double)(now.Idle - p.Idle) / (now.Total - p.Total);
        return [MetricSample.Ok(TelemetryMetrics.CpuUsage, Math.Round(Math.Clamp(busy, 0, 1) * 100, 1))];
    }

    public void Reset() => _prev = null;
}

/// <summary>Bellek: GlobalMemoryStatusEx.</summary>
public sealed partial class MemorySource : ITelemetrySource
{
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    public IReadOnlyList<string> Metrics { get; } = [TelemetryMetrics.RamUsage, TelemetryMetrics.RamUsed, TelemetryMetrics.RamTotal];

    public IEnumerable<MetricSample> Sample()
    {
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref s) || s.TotalPhys == 0) return Metrics.Select(MetricSample.Unavailable);
        double used = s.TotalPhys - s.AvailPhys;
        return
        [
            MetricSample.Ok(TelemetryMetrics.RamUsage, Math.Round(used / s.TotalPhys * 100, 1)),
            MetricSample.Ok(TelemetryMetrics.RamUsed, used),
            MetricSample.Ok(TelemetryMetrics.RamTotal, s.TotalPhys),
        ];
    }

    public void Reset() { }
}

/// <summary>Ağ hızı: çalışan, loopback/tünel olmayan bağdaştırıcıların bayt sayaçlarının farkı.</summary>
public sealed class NetworkSource(TimeProvider? time = null) : ITelemetrySource
{
    readonly TimeProvider _time = time ?? TimeProvider.System;
    (long Down, long Up, long Ticks)? _prev;
    public IReadOnlyList<string> Metrics { get; } = [TelemetryMetrics.NetDown, TelemetryMetrics.NetUp];

    public IEnumerable<MetricSample> Sample()
    {
        long down = 0, up = 0;
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var st = n.GetIPStatistics();
                down += st.BytesReceived;
                up += st.BytesSent;
            }
            catch (NetworkInformationException) { }
        }
        var now = (Down: down, Up: up, Ticks: _time.GetTimestamp());
        var prev = _prev;
        _prev = now;
        if (prev is not { } p) return Metrics.Select(MetricSample.Pending);
        double sec = _time.GetElapsedTime(p.Ticks, now.Ticks).TotalSeconds;
        // Bağdaştırıcı kaybolursa toplam düşebilir: negatif hız yerine bekleniyor
        if (sec <= 0 || now.Down < p.Down || now.Up < p.Up) return Metrics.Select(MetricSample.Pending);
        return [MetricSample.Ok(TelemetryMetrics.NetDown, Math.Round((now.Down - p.Down) / sec)), MetricSample.Ok(TelemetryMetrics.NetUp, Math.Round((now.Up - p.Up) / sec))];
    }

    public void Reset() => _prev = null;
}

/// <summary>
/// Disk ve GPU: Windows performans sayaçları (PDH, dile bağımsız İngilizce yollar). GPU sayaçları Windows 10 1709+ ve
/// WDDM 2 sürücüsü ister; yoksa unavailable. GPU yükü, Görev Yöneticisi'ndeki gibi 3D motor kullanımlarının toplamıdır.
/// </summary>
public sealed partial class PdhSource : ITelemetrySource, IDisposable
{
    const uint PdhFmtDouble = 0x200, PdhFmtNoCap100 = 0x8000, PdhMoreData = 0x800007D2, PdhCstatusValid = 0, PdhCstatusNewData = 1;

    [StructLayout(LayoutKind.Sequential)] struct FmtValue { public uint CStatus; public double Value; }
    [StructLayout(LayoutKind.Sequential)] struct FmtItem { public IntPtr Name; public FmtValue Value; }

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQuery(string? source, IntPtr userData, out IntPtr query);
    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [LibraryImport("pdh.dll")] private static partial uint PdhCollectQueryData(IntPtr query);
    [LibraryImport("pdh.dll")] private static partial uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out FmtValue value);
    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static partial uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint count, IntPtr buffer);
    [LibraryImport("pdh.dll")] private static partial uint PdhCloseQuery(IntPtr query);

    readonly IntPtr _query;
    readonly Dictionary<string, (IntPtr Counter, bool Sum, double Scale)> _counters = new(StringComparer.Ordinal);
    bool _primed;

    public IReadOnlyList<string> Metrics { get; } =
        [TelemetryMetrics.DiskActivity, TelemetryMetrics.DiskRead, TelemetryMetrics.DiskWrite, TelemetryMetrics.GpuUsage, TelemetryMetrics.GpuMemoryUsed];

    PdhSource(IntPtr query) => _query = query;

    public static ITelemetrySource Create()
    {
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out var q) != 0) return new FixedUnavailableSource(new PdhSource(IntPtr.Zero).Metrics.ToArray());
            var s = new PdhSource(q);
            s.Add(TelemetryMetrics.DiskActivity, @"\PhysicalDisk(_Total)\% Idle Time", sum: false, scale: -1);
            s.Add(TelemetryMetrics.DiskRead, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", sum: false);
            s.Add(TelemetryMetrics.DiskWrite, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", sum: false);
            s.Add(TelemetryMetrics.GpuUsage, @"\GPU Engine(*engtype_3D)\Utilization Percentage", sum: true);
            s.Add(TelemetryMetrics.GpuMemoryUsed, @"\GPU Adapter Memory(*)\Dedicated Usage", sum: true);
            return s;
        }
        catch (DllNotFoundException) { return new FixedUnavailableSource(TelemetryMetrics.DiskActivity, TelemetryMetrics.DiskRead, TelemetryMetrics.DiskWrite, TelemetryMetrics.GpuUsage, TelemetryMetrics.GpuMemoryUsed); }
    }

    /// <param name="scale">-1: %100'den çıkar (boşta süre → etkinlik).</param>
    void Add(string id, string path, bool sum, double scale = 1)
    {
        if (PdhAddEnglishCounter(_query, path, IntPtr.Zero, out var c) == 0) _counters[id] = (c, sum, scale);
    }

    public IEnumerable<MetricSample> Sample()
    {
        bool collected = _query != IntPtr.Zero && PdhCollectQueryData(_query) == 0;
        bool first = !_primed;
        _primed = collected;
        var list = new List<MetricSample>();
        foreach (var id in Metrics)
        {
            if (!collected || !_counters.TryGetValue(id, out var c)) { list.Add(MetricSample.Unavailable(id)); continue; }
            if (first) { list.Add(MetricSample.Pending(id)); continue; }   // oran sayaçları iki örnek ister
            double? v = c.Sum ? SumArray(c.Counter) : Single(c.Counter);
            if (v is not { } x) { list.Add(MetricSample.Pending(id)); continue; }
            if (c.Scale < 0) x = 100 - x;
            bool percent = TelemetryMetrics.UnitOf(id) == "%";
            list.Add(MetricSample.Ok(id, percent ? Math.Round(Math.Clamp(x, 0, 100), 1) : Math.Round(Math.Max(0, x))));
        }
        return list;
    }

    static double? Single(IntPtr counter) =>
        PdhGetFormattedCounterValue(counter, PdhFmtDouble | PdhFmtNoCap100, IntPtr.Zero, out var v) == 0
        && v.CStatus is PdhCstatusValid or PdhCstatusNewData ? v.Value : null;

    static double? SumArray(IntPtr counter)
    {
        uint size = 0;
        uint r = PdhGetFormattedCounterArray(counter, PdhFmtDouble | PdhFmtNoCap100, ref size, out _, IntPtr.Zero);
        if (r != PdhMoreData || size == 0) return r == 0 ? 0 : null;   // örnek yok = 0 (ör. hiç 3D işlemi yok)
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, PdhFmtDouble | PdhFmtNoCap100, ref size, out var count, buf) != 0) return null;
            double sum = 0;
            int stride = Marshal.SizeOf<FmtItem>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<FmtItem>(buf + i * stride);
                if (item.Value.CStatus is PdhCstatusValid or PdhCstatusNewData) sum += item.Value.Value;
            }
            return sum;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public void Reset() => _primed = false;

    public void Dispose() { if (_query != IntPtr.Zero) PdhCloseQuery(_query); }
}

/// <summary>Bu PC'de bulunmayan kaynak: her zaman unavailable (sahte değer üretmez).</summary>
public sealed class FixedUnavailableSource(params string[] metrics) : ITelemetrySource
{
    public IReadOnlyList<string> Metrics { get; } = metrics;
    public IEnumerable<MetricSample> Sample() => Metrics.Select(MetricSample.Unavailable);
    public void Reset() { }
}
