using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Screens;

namespace MyG.MobileMonitor.Deck.Host;

/// <summary>
/// Kullanım modunu iki yönde eşitleyen hafif oturum (<see cref="DeckHostOptions.ModePath"/>). Tablet uygulaması açıkken,
/// Monitör ya da Deck modunda olması fark etmeden bağlı kalır. Mod okunur, Monitör/Deck arasında değiştirilir ve PC isterse cihaz şarj gücünü bildirir;
/// Deck profili, telemetri ve komutlar bu oturumdan kullanılamaz. "Kullanılmıyor" cihaz bağlanamaz.
/// <para><c>chargeOnly</c>: arka plan şarj oturumu (<see cref="DeckHostOptions.ChargePath"/>). Aynı doğrulama ve hız sınırı geçerlidir;
/// mod okunamaz ve değiştirilemez, yalnız şarj aboneliği ve raporu taşınır.</para>
/// </summary>
public sealed class ModeLinkConnection(WebSocket ws, X509Certificate cert, DeckDeviceAuthorizer auth, string deviceId, string deviceName,
    Func<string, DeviceMode, Task>? changeMode, TimeProvider time, TimeSpan idleTimeout, Action<string> log, Action? onReady = null,
    Func<bool>? chargeWanted = null, Action<ChargeReport>? onCharge = null, bool chargeOnly = false, ISessionControl? session = null,
    IPAddress? localAddress = null) : IDisposable
{
    const int MaxMessageBytes = 4096;

    readonly ReplayGuard _replay = new(time);
    readonly DeckRateLimiter _rate = new(time);
    readonly SemaphoreSlim _send = new(1, 1);
    bool _ready, _chargeSubscribed;
    string? _sentState;   // _send kilidi içinde okunur ve yazılır

    public string DeviceId => deviceId;
    /// <summary>Bağlantının PC tarafındaki adresi: cihazın kablodan mı Wi-Fi'den mi geldiğini gösterir.</summary>
    public IPAddress? LocalAddress => localAddress;
    /// <summary>Açılış sırası; büyük olan daha yenidir.</summary>
    public long Order { get; init; }
    /// <summary>Tabletteki uygulamanın sürümü (session.hello); yalnız gösterim ve güncelleme uyarısı içindir.</summary>
    public string? AppVersion { get; private set; }

    public async Task RunAsync(CancellationToken stop)
    {
        var buf = new byte[MaxMessageBytes];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
                idle.CancelAfter(idleTimeout);
                int n = 0;
                WebSocketReceiveResult r;
                do
                {
                    if (n == buf.Length) { await CloseAsync(WebSocketCloseStatus.MessageTooBig, "Mesaj çok büyük"); return; }
                    r = await ws.ReceiveAsync(new ArraySegment<byte>(buf, n, buf.Length - n), idle.Token);
                    if (r.MessageType != WebSocketMessageType.Text) { await CloseAsync(WebSocketCloseStatus.NormalClosure, "Kapatıldı"); return; }
                    n += r.Count;
                } while (!r.EndOfMessage);

                try { await HandleAsync(buf.AsMemory(0, n)); }
                catch (DeckProtocolException ex)
                {
                    await SendRawAsync(DeckCodec.EncodeError(ex, time));
                    if (!_ready || _rate.ShouldDisconnect) { await CloseAsync(WebSocketCloseStatus.PolicyViolation, "Geçersiz istek"); return; }
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { if (ws.State is not (WebSocketState.Closed or WebSocketState.Aborted)) ws.Abort(); }
    }

    async Task HandleAsync(ReadOnlyMemory<byte> raw)
    {
        var e = DeckCodec.Decode(raw.Span);
        if (!_ready)
        {
            if (e.Type != DeckMessageTypes.SessionHello) throw new DeckProtocolException(DeckErrorCodes.Forbidden, "Önce session.hello gönderilmeli.", e.MessageId);
            _replay.Anchor(e.TimestampUtc);
        }
        _replay.Check(e);
        _rate.Take(e);
        switch (e.Type)
        {
            case DeckMessageTypes.SessionHello:
                AppVersion = DeckCodec.ReadPayload<SessionHello>(e).AppVersion;
                if (chargeOnly)
                {
                    // Yeniden denetlenir: el sıkışma sürerken eşleşme kaldırılmış olabilir
                    if (auth.AuthorizeCharge(cert, out var reason) is null) throw new DeckProtocolException(DeckErrorCodes.Forbidden, reason, e.MessageId);
                    _ready = true;
                    await SyncChargeAsync(e.MessageId);
                    break;
                }
                _ready = true;
                await SendAsync(DeckMessageTypes.ModeState, new ModeState(RequireMode(e)), e.MessageId);
                await SyncChargeAsync();
                await SyncSessionAsync();
                onReady?.Invoke();
                break;
            case DeckMessageTypes.Ping: await SendAsync(DeckMessageTypes.Pong, new Empty(), e.MessageId); break;
            case DeckMessageTypes.Pong: break;
            case DeckMessageTypes.SessionClose: await CloseAsync(WebSocketCloseStatus.NormalClosure, "İstemci kapattı"); break;
            case DeckMessageTypes.ModeSet when !chargeOnly: await SetModeAsync(e); break;
            case DeckMessageTypes.SessionSet when !chargeOnly && session is not null: await SetSessionAsync(e, session); break;
            case DeckMessageTypes.ChargeReport: HandleCharge(e); break;
            default: throw new DeckProtocolException(DeckErrorCodes.UnknownType, $"Bu oturumda desteklenmeyen tip: '{e.Type}'.", e.MessageId);
        }
    }

    /// <summary>
    /// Geçersiz ya da istenmeyen rapor sessizce atlanır: tablet her <c>error</c> yanıtını süren mod isteğinin reddi sayar.
    /// </summary>
    void HandleCharge(DeckEnvelope e)
    {
        if (chargeWanted?.Invoke() != true) return;
        ChargeReport r;
        try { r = DeckCodec.ReadPayload<ChargeReport>(e); }
        catch (DeckProtocolException) { return; }
        if (r.IsValid()) onCharge?.Invoke(r);
    }

    /// <summary>Ayarın güncel hali cihaza son bildirilenden farklıysa bildirir. Mod oturumunda ayar kapalıyken bağlanan cihaza bir şey gönderilmez.</summary>
    /// <param name="replyTo">Şarj oturumunun <c>session.hello</c> kimliği; verilirse durum değişmemiş (kapalı) olsa da yanıtlanır.</param>
    public async Task SyncChargeAsync(string? replyTo = null)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _send.WaitAsync(cts.Token);
            try
            {
                // Ayar kilit içinde okunur: bağlanma ile ayar değişikliği çakışsa da son gönderilen hep günceldir
                bool wanted = chargeWanted?.Invoke() == true;
                if (!_ready || (replyTo is null && wanted == _chargeSubscribed)) return;
                await ws.SendAsync(DeckCodec.Encode(DeckMessageTypes.ChargeSubscribe, new ChargeSubscribe(wanted, Background: true), time, replyTo), WebSocketMessageType.Text, true, cts.Token);
                _chargeSubscribed = wanted;
            }
            finally { _send.Release(); }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    async Task SetSessionAsync(DeckEnvelope e, ISessionControl control)
    {
        var request = DeckCodec.ReadPayload<SessionSet>(e);
        if (!request.IsValid()) throw new DeckProtocolException(DeckErrorCodes.Invalid, "Geçersiz ekran ya da ses seçimi.", e.MessageId);
        if (!auth.CanSwitchScreen(cert)) throw new DeckProtocolException(DeckErrorCodes.Forbidden, "Bu cihazın PC'yi kontrol izni yok. İzin PC'deki cihaz ayarlarından verilir.", e.MessageId);
        try { await control.SetAsync(deviceId, request); }
        catch (Exception ex)   // motor zaman aşımı (OperationCanceledException) da yanıtlanır
        {
            log($"Yayın ayarı: '{deviceName}' değiştiremedi: {ex.Message}");
            throw new DeckProtocolException(DeckErrorCodes.CommandFailed, ex is InvalidOperationException ? ex.Message : "PC bu değişikliği yapamadı.", e.MessageId);
        }
        await SyncSessionAsync(e.MessageId);
    }

    /// <summary>Yayın durumu cihaza son gönderilenden farklıysa gönderilir.</summary>
    /// <param name="replyTo">Yanıtlanan <c>session.set</c>; verilirse durum aynı olsa da gönderilir.</param>
    public async Task SyncSessionAsync(string? replyTo = null)
    {
        if (session is null || !_ready) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _send.WaitAsync(cts.Token);
            try
            {
                // Durum kilit içinde okunur: son gönderilen hep günceldir
                var state = session.StateFor(deviceId, auth.CanSwitchScreen(cert));
                var key = System.Text.Json.JsonSerializer.Serialize(state, DeckCodec.Json);
                if (replyTo is null && key == _sentState) return;
                await ws.SendAsync(DeckCodec.Encode(DeckMessageTypes.SessionState, state, time, replyTo), WebSocketMessageType.Text, true, cts.Token);
                _sentState = key;
            }
            finally { _send.Release(); }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    /// <summary>Güncel mod her seferinde PC kaydından okunur; eşleşme kalktıysa oturum hata alır.</summary>
    DeviceMode RequireMode(DeckEnvelope e) =>
        auth.AuthorizeModeLink(cert, out var reason)?.Mode ?? throw new DeckProtocolException(DeckErrorCodes.Forbidden, reason, e.MessageId);

    async Task SetModeAsync(DeckEnvelope e)
    {
        var target = DeckCodec.ReadPayload<ModeSet>(e).Mode;
        if (target is not (DeviceMode.Monitor or DeviceMode.Deck)) throw new DeckProtocolException(DeckErrorCodes.Invalid, "Yalnız Monitör ve Deck seçilebilir.", e.MessageId);
        if (RequireMode(e) != target)
        {
            if (changeMode is null) throw new DeckProtocolException(DeckErrorCodes.CommandFailed, "PC şu an mod değiştiremiyor.", e.MessageId);
            log($"Mod: '{deviceName}' tabletten {target} istedi.");
            try { await changeMode(deviceId, target); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log($"Mod: '{deviceName}' değiştirilemedi: {ex.Message}");
                throw new DeckProtocolException(DeckErrorCodes.CommandFailed, ex is InvalidOperationException ? ex.Message : "PC modu değiştiremedi.", e.MessageId);
            }
        }
        await SendAsync(DeckMessageTypes.ModeState, new ModeState(RequireMode(e)), e.MessageId);
    }

    /// <summary>Mod değişmek üzere: tablet açık yayını hata göstermeden kendisi kapatır.</summary>
    public Task NotifyChangingAsync(DeviceMode target) => PushAsync(DeckMessageTypes.ModeChanging, target);
    public Task NotifyStateAsync(DeviceMode mode) => PushAsync(DeckMessageTypes.ModeState, mode);

    async Task PushAsync(string type, DeviceMode mode)
    {
        if (!_ready) return;
        try { await SendAsync(type, new ModeState(mode), null); }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    Task SendAsync<T>(string type, T payload, string? replyTo) => SendRawAsync(DeckCodec.Encode(type, payload, time, replyTo));

    async Task SendRawAsync(byte[] bytes)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await _send.WaitAsync(cts.Token);
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, cts.Token); }
        finally { _send.Release(); }
    }

    public async Task CloseAsync(WebSocketCloseStatus status, string reason)
    {
        try
        {
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await ws.CloseOutputAsync(status, reason, cts.Token);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { if (ws.State != WebSocketState.Closed) ws.Abort(); }
    }

    public void Dispose() { ws.Dispose(); _send.Dispose(); }
}
