using System.Net.WebSockets;
using System.Threading.Channels;
using MyG.MobileMonitor.Audio;

namespace MyG.MobileMonitor.Deck.Host;

/// <summary>
/// Tek yönlü PC sesi oturumu (<see cref="DeckHostOptions.AudioPath"/>). Her ikili mesaj 10 ms PCM'dir (48 kHz, stereo, 16 bit, little-endian);
/// boş mesaj sesin durduğunu bildirir, sessizlikte mesaj gitmez. Tablet yalnız ping ve kapatma gönderir.
/// Kapanış kodu 1008: ses artık bu tabletin değil, tablet yeniden bağlanmaz.
/// </summary>
public sealed class AudioConnection(WebSocket ws, string deviceId, string deviceName, IDeckAudio audio, ILoopbackCapture capture, Action<string> log) : IDeckAudioSession, IDisposable
{
    /// <summary>Ağ yetişemezse en eski parça atılır; gecikme burada en çok 100 ms büyür.</summary>
    const int QueueChunks = 10;
    static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5), CloseTimeout = TimeSpan.FromSeconds(1);

    readonly TaskCompletionSource _closing = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string DeviceId => deviceId;

    public async Task RunAsync(CancellationToken stop)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var receiving = ReceiveAsync(cts.Token);
        if (!await audio.AttachAsync(deviceId, this))
        {
            await CloseAsync("Ses çıkışı olarak tablet seçili değil");
            await Task.WhenAny(receiving, Task.Delay(CloseTimeout, CancellationToken.None));
            await StopAsync(cts, receiving);
            return;
        }
        log($"Ses: '{deviceName}' dinliyor.");
        var queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(QueueChunks) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        var capturing = Task.Factory.StartNew(() => capture.Capture(c => queue.Writer.TryWrite(c), cts.Token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var sending = SendAsync(queue.Reader, cts.Token);
        bool ended = false;
        try
        {
            await Task.WhenAny(sending, receiving, capturing, _closing.Task);
            if (_closing.Task.IsCompleted) await Task.WhenAny(receiving, Task.Delay(CloseTimeout, CancellationToken.None));   // tablet nedeni okusun
            else if (receiving.IsCompletedSuccessfully)
            {
                ended = true;
                await SendCloseAsync(WebSocketCloseStatus.NormalClosure, "Kapatıldı");
            }
        }
        finally
        {
            await StopAsync(cts, sending, receiving, capturing);
            await audio.DetachAsync(this, ended);
            log($"Ses: '{deviceName}' {(ended ? "bıraktı" : "ayrıldı")}.");
        }
    }

    async Task StopAsync(CancellationTokenSource cts, params Task[] tasks)
    {
        cts.Cancel();
        try { await Task.WhenAll(tasks); }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
        catch (Exception ex) { log($"Ses yakalama durdu: {ex.Message}"); }
        ws.Abort();
    }

    async Task SendAsync(ChannelReader<byte[]> chunks, CancellationToken ct)
    {
        await foreach (var c in chunks.ReadAllAsync(ct))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(SendTimeout);
            await ws.SendAsync(c.AsMemory(), WebSocketMessageType.Binary, true, limit.Token);
        }
    }

    /// <summary>Tablet oturumu düzgün kapatınca biter; kopmada hata atar. Tabletten veri beklenmez, gelirse yok sayılır.</summary>
    async Task ReceiveAsync(CancellationToken ct)
    {
        var buf = new byte[256];
        while ((await ws.ReceiveAsync(buf.AsMemory(), ct)).MessageType != WebSocketMessageType.Close) { }
    }

    public async Task CloseAsync(string reason)
    {
        await SendCloseAsync(WebSocketCloseStatus.PolicyViolation, reason);
        _closing.TrySetResult();
    }

    async Task SendCloseAsync(WebSocketCloseStatus status, string reason)
    {
        try
        {
            using var cts = new CancellationTokenSource(CloseTimeout);
            await ws.CloseOutputAsync(status, reason, cts.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
    }

    public void Dispose() => ws.Dispose();
}
