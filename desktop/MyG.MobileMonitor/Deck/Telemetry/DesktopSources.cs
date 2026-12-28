using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using global::Windows.Media.Control;
using MyG.MobileMonitor.Deck.Commands;

namespace MyG.MobileMonitor.Deck.Telemetry;

/// <summary>Ses düzeyi, sessiz ve mikrofon durumu (1 = sessiz); uygulama sesleri ve ses çıkışları JSON metni olarak.</summary>
public sealed class AudioSource(AudioMixer mixer, DeckOutputs outputs) : ITelemetrySource
{
    const int MaxApps = 40;

    public IReadOnlyList<string> Metrics { get; } = [TelemetryMetrics.Volume, TelemetryMetrics.VolumeMuted, TelemetryMetrics.MicMuted, TelemetryMetrics.AudioApps, TelemetryMetrics.AudioOutputs, TelemetryMetrics.AudioTablet];

    static string Json<T>(T value) => System.Text.Json.JsonSerializer.Serialize(value, Protocol.DeckCodec.Json);

    public IEnumerable<MetricSample> Sample()
    {
        var sp = AudioEndpoint.Speaker();
        var mic = AudioEndpoint.Microphone();
        var apps = mixer.List();
        var outs = outputs.List();
        var tablet = outputs.Tablet();
        return
        [
            sp is null ? MetricSample.Unavailable(TelemetryMetrics.Volume) : MetricSample.Ok(TelemetryMetrics.Volume, sp.Volume),
            sp is null ? MetricSample.Unavailable(TelemetryMetrics.VolumeMuted) : MetricSample.Ok(TelemetryMetrics.VolumeMuted, sp.Muted ? 1 : 0),
            mic is null ? MetricSample.Unavailable(TelemetryMetrics.MicMuted) : MetricSample.Ok(TelemetryMetrics.MicMuted, mic.Muted ? 1 : 0),
            apps is null ? MetricSample.Unavailable(TelemetryMetrics.AudioApps)
                : MetricSample.Ok(TelemetryMetrics.AudioApps, apps.Count, Json(apps.Take(MaxApps))),
            outs.Count == 0 ? MetricSample.Unavailable(TelemetryMetrics.AudioOutputs) : MetricSample.Ok(TelemetryMetrics.AudioOutputs, outs.Count, Json(outs)),
            tablet is null ? MetricSample.Unavailable(TelemetryMetrics.AudioTablet) : MetricSample.Ok(TelemetryMetrics.AudioTablet, tablet.Selected ? 1 : 0, Json(tablet)),
        ];
    }

    public void Reset() => mixer.ResetRows();
}

/// <summary>Pil, açık kalma süresi ve sistem sürücüsünün doluluğu.</summary>
public sealed partial class SystemStateSource : ITelemetrySource
{
    [StructLayout(LayoutKind.Sequential)] struct PowerStatus { public byte Ac, Flag, Percent, Saver; public int Life, Full; }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus s);

    public IReadOnlyList<string> Metrics { get; } =
        [TelemetryMetrics.BatteryLevel, TelemetryMetrics.BatteryCharging, TelemetryMetrics.Uptime, TelemetryMetrics.StorageUsed, TelemetryMetrics.StorageFree];

    public IEnumerable<MetricSample> Sample()
    {
        bool battery = GetSystemPowerStatus(out var p) && (p.Flag & 128) == 0 && p.Percent <= 100;   // 128: pil yok
        yield return battery ? MetricSample.Ok(TelemetryMetrics.BatteryLevel, p.Percent) : MetricSample.Unavailable(TelemetryMetrics.BatteryLevel);
        yield return battery ? MetricSample.Ok(TelemetryMetrics.BatteryCharging, p.Ac == 1 ? 1 : 0) : MetricSample.Unavailable(TelemetryMetrics.BatteryCharging);
        yield return MetricSample.Ok(TelemetryMetrics.Uptime, Environment.TickCount64 / 60_000 * 60);   // dakikada bir değişir

        DriveInfo? d = null;
        try { d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!); if (!d.IsReady || d.TotalSize == 0) d = null; } catch (IOException) { d = null; }
        if (d is null)
        {
            yield return MetricSample.Unavailable(TelemetryMetrics.StorageUsed);
            yield return MetricSample.Unavailable(TelemetryMetrics.StorageFree);
            yield break;
        }
        yield return MetricSample.Ok(TelemetryMetrics.StorageUsed, Math.Round((1 - (double)d.TotalFreeSpace / d.TotalSize) * 100, 1));
        yield return MetricSample.Ok(TelemetryMetrics.StorageFree, Math.Round(d.TotalFreeSpace / 1e8) * 1e8);
    }

    public void Reset() { }
}

/// <summary>Ekran parlaklığı; WMI sorgusu görece pahalı olduğundan 5 örnekte bir okunur.</summary>
public sealed class BrightnessSource : ITelemetrySource
{
    int _tick;
    int? _last;
    public IReadOnlyList<string> Metrics { get; } = [TelemetryMetrics.Brightness];

    public IEnumerable<MetricSample> Sample()
    {
        if (_tick++ % 5 == 0) _last = DisplayBrightness.Get();
        return [_last is { } v ? MetricSample.Ok(TelemetryMetrics.Brightness, v) : MetricSample.Unavailable(TelemetryMetrics.Brightness)];
    }

    public void Reset() => _tick = 0;
}

/// <summary>Son aralıkta en çok CPU kullanan program (aynı adlı süreçler toplanır); 3 örnekte bir hesaplanır.</summary>
public sealed class TopProcessSource : ITelemetrySource
{
    Dictionary<int, (string Name, TimeSpan Cpu)>? _prev;
    long _prevTicks;
    int _tick;
    MetricSample _last = MetricSample.Pending(TelemetryMetrics.TopProcess);
    public IReadOnlyList<string> Metrics { get; } = [TelemetryMetrics.TopProcess];

    public IEnumerable<MetricSample> Sample()
    {
        if (_tick++ % 3 != 0) return [_last];
        var now = new Dictionary<int, (string Name, TimeSpan Cpu)>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try { if (p.Id > 4) now[p.Id] = (p.ProcessName, p.TotalProcessorTime); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }   // korumalı ya da kapanmış süreç
        var prev = _prev;
        double ms = Stopwatch.GetElapsedTime(_prevTicks).TotalMilliseconds * Environment.ProcessorCount;
        _prev = now;
        _prevTicks = Stopwatch.GetTimestamp();
        if (prev is null) return [_last = MetricSample.Pending(TelemetryMetrics.TopProcess)];
        var top = now.Where(x => prev.TryGetValue(x.Key, out var o) && o.Name == x.Value.Name)
            .GroupBy(x => x.Value.Name, x => (x.Value.Cpu - prev[x.Key].Cpu).TotalMilliseconds)
            .Select(g => (Name: g.Key, Ms: g.Sum())).OrderByDescending(x => x.Ms).FirstOrDefault();
        return [_last = top.Name is null || ms <= 0 ? MetricSample.Pending(TelemetryMetrics.TopProcess)
            : MetricSample.Ok(TelemetryMetrics.TopProcess, Math.Round(Math.Clamp(top.Ms / ms, 0, 1) * 100, 1), top.Name)];
    }

    public void Reset() { _prev = null; _tick = 0; _last = MetricSample.Pending(TelemetryMetrics.TopProcess); }
}

/// <summary>
/// Windows medya oturumu (Spotify, tarayıcı, oynatıcılar): başlık, sanatçı, süre. Oturum yokken ölçümler unavailable olur.
/// WinRT çağrıları 1 sn ile sınırlıdır.
/// </summary>
public sealed class MediaSource : ITelemetrySource
{
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    public IReadOnlyList<string> Metrics { get; } =
        [TelemetryMetrics.MediaPlaying, TelemetryMetrics.MediaTitle, TelemetryMetrics.MediaArtist, TelemetryMetrics.MediaPosition, TelemetryMetrics.MediaDuration];

    static T Wait<T>(global::Windows.Foundation.IAsyncOperation<T> op)
    {
        var t = op.AsTask();
        return t.Wait(1000) ? t.Result : throw new TimeoutException();
    }

    public IEnumerable<MetricSample> Sample()
    {
        _manager ??= Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
        if (_manager.GetCurrentSession() is not { } s) return Metrics.Select(MetricSample.Unavailable);
        var info = Wait(s.TryGetMediaPropertiesAsync());
        bool playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var t = s.GetTimelineProperties();
        double dur = t is null ? 0 : (t.EndTime - t.StartTime).TotalSeconds, pos = t is null ? 0 : (t.Position - t.StartTime).TotalSeconds;
        if (playing && t is not null && t.LastUpdatedTime.Year > 2000) pos += (DateTimeOffset.UtcNow - t.LastUpdatedTime).TotalSeconds;
        return
        [
            MetricSample.Ok(TelemetryMetrics.MediaPlaying, playing ? 1 : 0),
            MetricSample.Ok(TelemetryMetrics.MediaTitle, 0, Trim(info?.Title)),
            MetricSample.Ok(TelemetryMetrics.MediaArtist, 0, Trim(info?.Artist)),
            MetricSample.Ok(TelemetryMetrics.MediaPosition, Math.Round(Math.Clamp(pos, 0, Math.Max(0, dur)))),
            MetricSample.Ok(TelemetryMetrics.MediaDuration, Math.Round(Math.Max(0, dur))),
        ];
    }

    static string Trim(string? s) => s is null ? "" : s.Length > 200 ? s[..200] : s;

    public void Reset() => _manager = null;
}
