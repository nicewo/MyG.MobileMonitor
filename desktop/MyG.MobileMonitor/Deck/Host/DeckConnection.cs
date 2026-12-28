using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using MyG.MobileMonitor.Deck.Commands;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Deck.Telemetry;

namespace MyG.MobileMonitor.Deck.Host;

/// <summary>
/// Doğrulanmış tek Deck oturumu. Mesajlar sırayla işlenir; gönderimler (yanıt + itme) tek kilitle sıralanır.
/// İlk mesaj <c>session.hello</c> olmalıdır. Her mesaj: kod çözme → tekrar koruması → hız sınırı → işleme.
/// Düzenleme izni ve mod her <c>profile.update</c>'te PC kaydından yeniden okunur.
/// </summary>
public sealed class DeckConnection : IDisposable
{
    const int MaxConsecutiveErrors = 10;

    readonly WebSocket _ws;
    readonly X509Certificate _cert;
    readonly DeckDeviceAuthorizer _auth;
    readonly DeckProfileStore _profiles;
    readonly TimeProvider _time;
    readonly TimeSpan _idle;
    readonly Action<string> _log;
    readonly ReplayGuard _replay;
    readonly DeckRateLimiter _rate;
    readonly SemaphoreSlim _send = new(1, 1);
    readonly TelemetryCollector? _telemetry;
    readonly IDeckCommandExecutor? _commands;
    readonly Audio.IDeckAudio? _audio;
    bool _clipboard;
    string? _foreground, _focusSent;
    readonly object _subGate = new();
    readonly HashSet<string> _subs = new(StringComparer.Ordinal);
    readonly Dictionary<string, (string Status, double? Value, string? Text)> _lastSent = new(StringComparer.Ordinal);
    bool _demand;
    bool _ready;
    int _errors;
    public const int MaxSubscriptions = 32;

    public DeckPrincipal Principal { get; private set; }
    public DeckScreenClass ScreenClass { get; private set; }

    public DeckConnection(WebSocket ws, DeckPrincipal principal, X509Certificate cert, DeckDeviceAuthorizer auth, DeckProfileStore profiles,
        TimeProvider time, TimeSpan idleTimeout, Action<string> log, TelemetryCollector? telemetry = null, IDeckCommandExecutor? commands = null, Audio.IDeckAudio? audio = null)
    {
        _audio = audio;
        _commands = commands;
        _telemetry = telemetry;
        _ws = ws; Principal = principal; _cert = cert; _auth = auth; _profiles = profiles; _time = time; _idle = idleTimeout; _log = log;
        _replay = new ReplayGuard(time);
        _rate = new DeckRateLimiter(time);
    }

    string AssignedProfileId => _profiles.Resolve(Principal.DeckProfileId).Id;

    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (_ws.State == WebSocketState.Open)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
                idle.CancelAfter(_idle);
                byte[]? msg;
                try { msg = await ReceiveAsync(idle.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { await CloseAsync(WebSocketCloseStatus.PolicyViolation, "Zaman aşımı"); return; }
                if (msg is null) { await CloseAsync(WebSocketCloseStatus.NormalClosure, "Kapatıldı"); return; }

                try
                {
                    await HandleAsync(msg);
                    _errors = 0;
                }
                catch (DeckProtocolException ex)
                {
                    await SendRawAsync(DeckCodec.EncodeError(ex, _time));
                    if (!_ready && ex.Code != DeckErrorCodes.RateLimited) { await CloseAsync(WebSocketCloseStatus.PolicyViolation, "Oturum açılamadı"); return; }
                    if (_rate.ShouldDisconnect || ++_errors >= MaxConsecutiveErrors) { await CloseAsync(WebSocketCloseStatus.PolicyViolation, "Çok fazla hatalı istek"); return; }
                }
            }
        }
        catch (DeckCloseException ex) { await CloseAsync(ex.Status, ex.Message); }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    sealed class DeckCloseException(WebSocketCloseStatus status, string message) : Exception(message)
    {
        public WebSocketCloseStatus Status { get; } = status;
    }

    async Task<byte[]?> ReceiveAsync(CancellationToken ct)
    {
        var chunk = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await _ws.ReceiveAsync(chunk, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            if (r.MessageType != WebSocketMessageType.Text) throw new DeckCloseException(WebSocketCloseStatus.InvalidMessageType, "Yalnız metin mesajı");
            if (ms.Length + r.Count > DeckCodec.MaxMessageBytes) throw new DeckCloseException(WebSocketCloseStatus.MessageTooBig, "Mesaj çok büyük");
            ms.Write(chunk, 0, r.Count);
            if (r.EndOfMessage) return ms.ToArray();
        }
    }

    async Task HandleAsync(byte[] raw)
    {
        var e = DeckCodec.Decode(raw);
        if (!_ready)
        {
            if (e.Type != DeckMessageTypes.SessionHello)
                throw new DeckProtocolException(DeckErrorCodes.Forbidden, "Önce session.hello gönderilmeli.", e.MessageId);
            _replay.Anchor(e.TimestampUtc);
        }
        _replay.Check(e);
        _rate.Take(e);

        switch (e.Type)
        {
            case DeckMessageTypes.SessionHello:
            {
                if (_ready) throw new DeckProtocolException(DeckErrorCodes.BadRequest, "Oturum zaten açık.", e.MessageId);
                var h = DeckCodec.ReadPayload<SessionHello>(e);
                if (h.ProtocolVersion < DeckCodec.CurrentVersion)
                    throw new DeckProtocolException(DeckErrorCodes.UnsupportedVersion, $"Desteklenen protokol sürümü: {DeckCodec.CurrentVersion}.", e.MessageId);
                ScreenClass = h.ScreenClass;
                _ready = true;
                var p = _profiles.Resolve(Principal.DeckProfileId);
                await SendAsync(DeckMessageTypes.SessionReady,
                    new SessionReady(DeckCodec.CurrentVersion, Principal.DeviceId, Principal.DeviceName, Principal.CanEditDeck, p.Id, p.Revision, Principal.CanControlPc, _audio is not null), e.MessageId);
                break;
            }
            case DeckMessageTypes.SessionClose:
                throw new DeckCloseException(WebSocketCloseStatus.NormalClosure, "İstemci kapattı");
            case DeckMessageTypes.Ping:
                await SendAsync(DeckMessageTypes.Pong, new Empty(), e.MessageId);
                break;
            case DeckMessageTypes.Pong:
                break;
            case DeckMessageTypes.ProfileList:
                await SendAsync(DeckMessageTypes.ProfileListResult,
                    new ProfileListResult(_profiles.GetAll().Select(p => new ProfileSummary(p.Id, p.Content.Name, p.Revision)).ToList()), e.MessageId);
                break;
            case DeckMessageTypes.ProfileGet:
            {
                var id = DeckCodec.ReadPayload<ProfileGet>(e).ProfileId ?? AssignedProfileId;
                var p = _profiles.Get(id) ?? throw new DeckProtocolException(DeckErrorCodes.NotFound, "Profil bulunamadı.", e.MessageId);
                await SendAsync(DeckMessageTypes.ProfileSnapshot, new ProfileSnapshot(p), e.MessageId);
                _focusSent = null;
                await NotifyForegroundAsync(_foreground);
                break;
            }
            case DeckMessageTypes.ProfileUpdate:
                await UpdateAsync(e);
                break;
            case DeckMessageTypes.TelemetrySubscribe:
                await SubscribeAsync(e);
                break;
            case DeckMessageTypes.WidgetCommand:
                await CommandAsync(e);
                break;
            case DeckMessageTypes.ClipboardSubscribe:
                await SubscribeClipboardAsync(e);
                break;
            case DeckMessageTypes.ShortcutList:
                await SendAsync(DeckMessageTypes.ShortcutListResult,
                    new ShortcutListResult((_commands?.Shortcuts ?? []).Select(s => new ShortcutSummary(s.Id, s.Title, s.Kind, s.Icon)).ToList()), e.MessageId);
                break;
            default:
                throw new DeckProtocolException(DeckErrorCodes.UnknownType, $"Desteklenmeyen tip: '{e.Type}'.", e.MessageId);
        }
    }

    async Task UpdateAsync(DeckEnvelope e)
    {
        var u = DeckCodec.ReadPayload<ProfileUpdate>(e);
        // Yetki oturum açılışındaki kopyadan değil, güncel kayıttan
        var fresh = _auth.Authorize(_cert, out var reason);
        if (fresh is null) throw new DeckCloseException(WebSocketCloseStatus.PolicyViolation, reason);
        Principal = fresh;
        if (!fresh.CanEditDeck) throw new DeckProtocolException(DeckErrorCodes.Forbidden, "Bu cihazın Deck düzenleme izni yok. İzin PC'den verilir.", e.MessageId);
        if (u.ProfileId != AssignedProfileId) throw new DeckProtocolException(DeckErrorCodes.Forbidden, "Yalnız cihaza atanmış profil düzenlenebilir.", e.MessageId);

        var r = _profiles.Update(u.ProfileId, u.BaseRevision, u.Content);
        switch (r.Status)
        {
            case DeckUpdateStatus.Ok:
                _log($"Deck: '{fresh.DeviceName}' profili güncelledi ({r.Profile!.Id} r{r.Profile.Revision}).");
                await SendAsync(DeckMessageTypes.ProfileSnapshot, new ProfileSnapshot(r.Profile), e.MessageId);
                break;
            case DeckUpdateStatus.Conflict:
                await SendAsync(DeckMessageTypes.Error, new DeckError(DeckErrorCodes.Conflict, "Profil başka bir yerden değişti; güncel profili alıp yeniden uygulayın.", Current: r.Profile), e.MessageId);
                break;
            case DeckUpdateStatus.Invalid:
                await SendAsync(DeckMessageTypes.Error, new DeckError(DeckErrorCodes.Invalid, "Profil geçersiz.", r.Errors.ToList()), e.MessageId);
                break;
            default:
                throw new DeckProtocolException(DeckErrorCodes.NotFound, "Profil bulunamadı.", e.MessageId);
        }
    }

    /// <summary>
    /// Kontrol izni her komutta PC kaydından yeniden okunur. Reddedilen dokunuşlar yanıtla bildirilir; bağlantıyı
    /// kapatan "art arda hatalı istek" sayacına girmez (kullanıcı izinsiz düğmeye tekrar tekrar dokunabilir).
    /// </summary>
    async Task CommandAsync(DeckEnvelope e)
    {
        var c = DeckCodec.ReadPayload<WidgetCommand>(e);
        var fresh = _auth.Authorize(_cert, out var reason);
        if (fresh is null) throw new DeckCloseException(WebSocketCloseStatus.PolicyViolation, reason);
        Principal = fresh;

        Task Reject(string code, string message) => SendAsync(DeckMessageTypes.Error, new DeckError(code, message), e.MessageId);
        if (!fresh.CanControlPc || _commands is null) { await Reject(DeckErrorCodes.Forbidden, "Bu cihazın PC'yi kontrol izni yok. İzin PC'deki cihaz ayarlarından verilir."); return; }

        var w = _profiles.Resolve(fresh.DeckProfileId).Content.Pages.SelectMany(p => p.Widgets).FirstOrDefault(x => x.Id == c.WidgetId);
        if (w is null) { await Reject(DeckErrorCodes.NotFound, "Bu widget artık panelde yok."); return; }
        if (DeckCommand.Resolve(w, c.Command, c.Value) is not { } cmd) { await Reject(DeckErrorCodes.Invalid, "Bu widget bu komutu desteklemiyor."); return; }
        if (cmd.NeedsConfirm && !c.Confirmed) { await Reject(DeckErrorCodes.ConfirmRequired, "Bu eylem onay ister."); return; }

        try
        {
            if (cmd.Action == DeckCommand.SelectTablet)
                await (_audio ?? throw new InvalidOperationException("Bu PC sesi tablete veremiyor.")).SelectAsync(fresh.DeviceId, fresh.DeviceName);
            else
            {
                _commands.Execute(cmd, this);
                if (cmd.Action == DeckCommand.SelectOutput && _audio is not null) await _audio.ReleaseAsync();   // çıkış geçtikten sonra: geçemezse ses tablette kalır
            }
        }
        catch (InvalidOperationException ex)
        {
            _log($"Deck: '{fresh.DeviceName}' {cmd.Action} başarısız: {ex.Message}");
            await Reject(DeckErrorCodes.CommandFailed, ex.Message);
            return;
        }
        if (cmd.Value is null) _log($"Deck: '{fresh.DeviceName}' {cmd.Action}");   // kaydırma sırasındaki düzey komutları günlüğü doldurmasın
        await SendAsync(DeckMessageTypes.WidgetCommandResult, new WidgetCommandResult(c.WidgetId), e.MessageId);
    }

    /// <summary>Pano kişisel içerik taşır: yalnız PC'yi kontrol izni olan cihaz görebilir.</summary>
    async Task SubscribeClipboardAsync(DeckEnvelope e)
    {
        var active = DeckCodec.ReadPayload<ClipboardSubscribe>(e).Active;
        var fresh = _auth.Authorize(_cert, out var reason);
        if (fresh is null) throw new DeckCloseException(WebSocketCloseStatus.PolicyViolation, reason);
        Principal = fresh;
        _clipboard = active && fresh.CanControlPc && _commands?.Clipboard is not null;
        if (_clipboard) _commands!.Clipboard!.EnsureStarted();
        await SendAsync(DeckMessageTypes.ClipboardItems, CurrentClipboard(), e.MessageId);
    }

    ClipboardItems CurrentClipboard()
    {
        const int max = 4000;
        return new((_clipboard ? _commands!.Clipboard!.Items : []).Select(x => new ClipboardEntry(x.Id, x.Text.Length > max ? x.Text[..max] : x.Text, x.Text.Length > max)).ToList());
    }

    /// <summary>Öndeki program değişti; sayfa eşleşmesi değiştiyse bildirilir.</summary>
    public Task NotifyForegroundAsync(string? app)
    {
        _foreground = app;
        if (!_ready) return Task.CompletedTask;
        var page = app is null ? null : _profiles.Resolve(Principal.DeckProfileId).Content.Pages.FirstOrDefault(p => p.Apps?.Contains(app, StringComparer.OrdinalIgnoreCase) == true)?.Id;
        if (page == _focusSent) return Task.CompletedTask;
        _focusSent = page;
        return SafeSendAsync(DeckMessageTypes.PageFocus, new PageFocus(page));
    }

    public Task NotifyClipboardAsync() => _ready && _clipboard ? SafeSendAsync(DeckMessageTypes.ClipboardItems, CurrentClipboard()) : Task.CompletedTask;

    async Task SubscribeAsync(DeckEnvelope e)
    {
        var ids = DeckCodec.ReadPayload<TelemetrySubscribe>(e).Metrics;
        if (ids.Count > MaxSubscriptions) throw new DeckProtocolException(DeckErrorCodes.BadRequest, $"En çok {MaxSubscriptions} ölçüme abone olunabilir.", e.MessageId);
        foreach (var id in ids)
            if (id is null || !TelemetryMetrics.IsKnown(id))
                throw new DeckProtocolException(DeckErrorCodes.BadRequest, $"Bilinmeyen ölçüm: '{id}'.", e.MessageId);

        TelemetrySnapshot snap;
        lock (_subGate)
        {
            _subs.Clear();
            foreach (var id in ids) _subs.Add(id);
            _lastSent.Clear();
            SetDemand(_subs.Count > 0);
            var states = _telemetry is null
                ? _subs.Select(id => (MetricSample.Unavailable(id), (IReadOnlyList<double?>)[])).ToList()
                : _telemetry.Snapshot(_subs);
            foreach (var (cur, _) in states) _lastSent[cur.Id] = (cur.Status, cur.Value, cur.Text);
            snap = new TelemetrySnapshot(
                _telemetry is null || _telemetry.Interval == Timeout.InfiniteTimeSpan ? 0 : (int)_telemetry.Interval.TotalMilliseconds,
                states.Select(s => new TelemetryMetricState(s.Item1.Id, TelemetryMetrics.UnitOf(s.Item1.Id), s.Item1.Status, s.Item1.Value, s.Item2.ToList(), s.Item1.Text)).ToList());
        }
        await SendAsync(DeckMessageTypes.TelemetrySnapshot, snap, e.MessageId);
    }

    void SetDemand(bool on)
    {
        if (_telemetry is null || on == _demand) return;
        _demand = on;
        if (on) _telemetry.AddDemand(); else _telemetry.RemoveDemand();
    }

    /// <summary>Toplayıcının her örneğinde: abone olunan ve değişen değerler <c>telemetry.delta</c> olarak gönderilir.</summary>
    public Task OnSampledAsync(IReadOnlyList<MetricSample> samples)
    {
        List<TelemetryValue> changed;
        lock (_subGate)
        {
            if (!_ready || _subs.Count == 0) return Task.CompletedTask;
            changed = new();
            foreach (var m in samples)
            {
                if (!_subs.Contains(m.Id)) continue;
                if (_lastSent.TryGetValue(m.Id, out var last) && last.Status == m.Status && last.Value == m.Value && last.Text == m.Text) continue;
                _lastSent[m.Id] = (m.Status, m.Value, m.Text);
                changed.Add(new TelemetryValue(m.Id, m.Status, m.Value, m.Text));
            }
        }
        return changed.Count == 0 ? Task.CompletedTask : SafeSendAsync(DeckMessageTypes.TelemetryDelta, new TelemetryDelta(changed));
    }

    /// <summary>Kaydedilen değişiklik; yalnız bu cihazın profiliyse ve oturum açıksa itilir.</summary>
    public Task NotifyProfileChangedAsync(DeckProfile p) =>
        _ready && p.Id == AssignedProfileId ? SafeSendAsync(DeckMessageTypes.ProfileChanged, new ProfileChanged(p)) : Task.CompletedTask;

    /// <summary>Atanmış profil silindiyse cihaz varsayılana düşer ve bunu öğrenir.</summary>
    public Task NotifyProfileDeletedAsync(string deletedId, DeckProfile fallback) =>
        _ready && Principal.DeckProfileId == deletedId ? SafeSendAsync(DeckMessageTypes.ProfileChanged, new ProfileChanged(fallback)) : Task.CompletedTask;

    async Task SafeSendAsync<T>(string type, T payload)
    {
        try { await SendAsync(type, payload, null); }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    Task SendAsync<T>(string type, T payload, string? replyTo) => SendRawAsync(DeckCodec.Encode(type, payload, _time, replyTo));

    async Task SendRawAsync(byte[] bytes)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await _send.WaitAsync(cts.Token);
        try { await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, cts.Token); }
        finally { _send.Release(); }
    }

    public async Task CloseAsync(WebSocketCloseStatus status, string reason)
    {
        try
        {
            if (_ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _ws.CloseOutputAsync(status, reason.Length > 100 ? reason[..100] : reason, cts.Token);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { if (_ws.State != WebSocketState.Closed) _ws.Abort(); }
    }

    public void Dispose()
    {
        lock (_subGate) SetDemand(false);
        _commands?.Closed(this);
        _ws.Dispose();
        _send.Dispose();
    }
}
