using System.Net.Http;
using System.Text.Json;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Screens;

namespace MyG.MobileMonitor.Audio;

/// <summary>
/// Sesin yönü: PC, tablet ya da ikisi. PC'nin hoparlörü tek olduğu için seçim bütün tabletlere ortaktır.
/// "PC" seçeneğinde tablet kendi çıkışını kısar; ses akışı hiçbir seçenekte kesilmez.
/// <para>Deck modundaki tablet yayın almaz; sesi ayrı oturumdan dinler (<see cref="IDeckAudio"/>) ve bu, motor kapalıyken de çalışır.
/// Susturma ve süreler aynıdır. Yayın başlayınca Deck oturumu kapanır, ses yayından gider.</para>
/// </summary>
/// <param name="dedicated">"Tablet ses cihazı" seçili ve bağlı: motor yalnız onu yakalar, PC hoparlörünü susturmanın anlamı yoktur.</param>
public sealed class AudioSwitchService(Func<IDisplayEngine?> engine, SpeakerSilencer silencer, Func<bool> dedicated, TimeProvider? time = null, Action<string>? log = null) : IDeckAudio
{
    /// <summary>Deck'te ses çıkışı olarak seçilen tablet.</summary>
    /// <param name="Session">Açık ses oturumu; null: daha bağlanmadı ya da koptu.</param>
    /// <param name="Leaving">Monitör moduna geçiyor: yayını başlayana kadar seçimi korunur.</param>
    sealed record DeckListener(string DeviceId, string Name, IDeckAudioSession? Session = null, bool Leaving = false);

    const string TakenByStream = "Ses yayından veriliyor";

    readonly AudioHold _hold = new(time ?? TimeProvider.System);
    readonly SemaphoreSlim _gate = new(1, 1);
    volatile IReadOnlySet<string> _streaming = new HashSet<string>();
    volatile IReadOnlyList<SessionAudio> _modes = [];
    volatile DeckListener? _deck;   // yalnız _gate içinde değişir
    volatile bool _deckActive;

    public event Action? StateChanged;

    public SessionAudio Mode => _hold.Mode;

    /// <summary>Cihaza gönderilecek duruma ses alanlarını ekler.</summary>
    public SessionState AddTo(SessionState s, string deviceId, bool allowed) =>
        s with { Audio = _hold.Mode, AudioModes = allowed && _streaming.Contains(deviceId) ? _modes.ToList() : [] };

    public async Task SetAsync(string deviceId, SessionAudio mode)
    {
        IDeckAudioSession? closing;
        await _gate.WaitAsync();
        try
        {
            var e = engine() ?? throw new InvalidOperationException("PC'de paylaşım kapalı.");
            _streaming = await e.GetStreamingDevicesAsync();
            if (!_streaming.Contains(deviceId)) throw new InvalidOperationException("Bu cihaz şu an yayın almıyor.");
            await Task.Run(() =>
            {
                if (mode != SessionAudio.Tablet) silencer.Release();
                else if (dedicated()) throw new InvalidOperationException("Tablet ses cihazı seçiliyken PC hoparlörü susturulmaz.");
                else if (Silence() != SilenceResult.Silent) throw new InvalidOperationException("Bu ses çıkışı susturulunca tablete de ses gitmiyor.");
                _hold.Set(mode);
                _modes = Modes();
            });
            closing = DropDeck();
        }
        finally { _gate.Release(); }
        if (closing is not null) await closing.CloseAsync(TakenByStream);
        log?.Invoke($"Ses: {mode}.");
        StateChanged?.Invoke();
    }

    /// <summary>Kullanıcının isteğiyle susturur: daha önce kendisi açmış olsa da.</summary>
    SilenceResult Silence()
    {
        var r = silencer.Enforce();
        return r == SilenceResult.UserUnmuted ? silencer.Enforce() : r;
    }

    IReadOnlyList<SessionAudio> Modes() =>
        !dedicated() && silencer.CanSilence() ? [SessionAudio.Pc, SessionAudio.Tablet, SessionAudio.Both] : [SessionAudio.Pc, SessionAudio.Both];

    /// <summary>Düzenli yoklama (birkaç saniyede bir): kopma süresi, çıkış aygıtı değişimi ve kullanıcının susturmayı kaldırması.</summary>
    public async Task TickAsync()
    {
        var e = engine();
        if ((e is null && _deck is null) || !await _gate.WaitAsync(0)) return;   // izlenecek bir şey yok ya da değişiklik sürüyor
        IDeckAudioSession? closing = null;
        try
        {
            var (alive, streaming) = e is null ? (false, false) : await ObserveAsync(e);
            if (_deck is { } d)
            {
                if (streaming)
                {
                    if (!_streaming.Contains(d.DeviceId)) _hold.Set(SessionAudio.Both);   // "yalnız tablet" seçimi başka tabletindi
                    closing = DropDeck();
                }
                else (alive, streaming) = (true, d.Session is not null);
            }
            await Task.Run(() =>
            {
                try { Follow(_hold.Update(alive, streaming)); }
                catch
                {
                    // Susturma sürdürülemiyorsa PC sesli kalır
                    _hold.Set(SessionAudio.Both);
                    silencer.Release();
                    throw;
                }
                _modes = _streaming.Count > 0 ? Modes() : [];
            });
            if (_deck is { } left && (_hold.AwayFor >= MirrorHold.HoldTime
                || (left.Leaving && (_hold.Mode != SessionAudio.Tablet || _hold.AwayFor >= AudioHold.Grace))))
            {
                DropDeck();
                _hold.Set(SessionAudio.Both);   // hoparlör yukarıda açıldı
            }
        }
        finally
        {
            UpdateDeckActive();
            _gate.Release();
            StateChanged?.Invoke();
            if (closing is not null) await closing.CloseAsync(TakenByStream);
        }
    }

    void Follow(bool silence)
    {
        if (!silence) { silencer.Release(); return; }
        var r = dedicated() ? SilenceResult.Unsupported : silencer.Enforce();
        if (r == SilenceResult.Silent) return;
        silencer.Release();
        _hold.Set(SessionAudio.Both);
        log?.Invoke(r == SilenceResult.UserUnmuted ? "Ses: kullanıcı PC sesini açtı, ikisi birden." : "Ses: yeni çıkış susturulamıyor, ikisi birden.");
    }

    /// <summary>Motor yanıt vermezse yayın yok sayılır: takılan motor PC'yi sessiz bırakmasın.</summary>
    async Task<(bool Alive, bool Streaming)> ObserveAsync(IDisplayEngine e)
    {
        try
        {
            _streaming = await e.GetStreamingDevicesAsync();
            if (_streaming.Count > 0) return (true, true);
            return (await e.GetDisplayAsync() is not { Session.Length: 0 }, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or JsonException) { return (true, false); }
    }

    /// <summary>Cihazın yayını PC'den bilerek bitirildi: başka tablet dinlemiyorsa PC sesi beklemeden geri gelir.</summary>
    public async Task EndAsync(string deviceId)
    {
        if (engine() is null) return;
        await _gate.WaitAsync();
        try
        {
            if (_deck is not null || _streaming.Any(id => id != deviceId)) return;
            await Task.Run(silencer.Release);
            _hold.Set(SessionAudio.Both);
        }
        finally { _gate.Release(); }
        StateChanged?.Invoke();
    }

    /// <summary>Paylaşım kapandı ya da motor durdu. Deck tabletinin dinlediği ses motora bağlı değildir, sürer.</summary>
    public async Task ResetAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _streaming = new HashSet<string>();
            _modes = [];
            if (_deck is not { Leaving: false })
            {
                DropDeck();
                await Task.Run(silencer.Release);
                _hold.Set(SessionAudio.Both);
            }
        }
        finally { _gate.Release(); }
        StateChanged?.Invoke();
    }

    public void RestorePending() => silencer.RestorePending();

    /// <summary>Program kapanırken: beklemeden geri açar, sonraki susturmaları engeller.</summary>
    public void Shutdown() => silencer.Close();

    // ---- Deck tabletinde ses ----

    public bool DeckActive => _deckActive;

    /// <summary>Seçim var (tablet kopuk olsa da): <see cref="TickAsync"/> motor kapalıyken de çağrılmalı.</summary>
    public bool NeedsTick => _deck is not null;

    void UpdateDeckActive() => _deckActive = _deck is { Leaving: false } && _hold.AwayFor < AudioHold.Grace;

    /// <returns>Kilit bırakıldıktan sonra kapatılacak oturum.</returns>
    IDeckAudioSession? DropDeck()
    {
        var s = _deck?.Session;
        _deck = null;
        UpdateDeckActive();
        return s;
    }

    public DeckTabletOutput? TabletRow()
    {
        if (_streaming.Count > 0) return null;
        bool own = dedicated();
        string Name(bool alone) => own ? "Tablet (yalnız tablet ses cihazı)" : alone ? "Tablet" : "Tablet + PC";
        return _deckActive && _deck is { } d
            ? new(Name(_hold.Mode == SessionAudio.Tablet), true, d.DeviceId, d.Name)
            : new(Name(own || silencer.KnownToSilence() != false), false);
    }

    public async Task SelectAsync(string deviceId, string deviceName)
    {
        IDeckAudioSession? closing = null;
        SessionAudio mode;
        await _gate.WaitAsync();
        try
        {
            if (engine() is { } e && (await ObserveAsync(e)).Streaming) throw new InvalidOperationException("Ses şu an yayın alan tablete gidiyor.");
            mode = await Task.Run(() =>
            {
                if (!dedicated() && Silence() == SilenceResult.Silent) return SessionAudio.Tablet;
                silencer.Release();
                return SessionAudio.Both;   // PC susturulamıyor: ikisi birden duyar ve listede öyle yazar
            });
            _hold.Set(mode);
            var old = _deck;
            var kept = old is { Leaving: false } && old.DeviceId == deviceId ? old.Session : null;
            if (kept is null) closing = old?.Session;
            _deck = new(deviceId, deviceName, kept);
            _hold.Update(true, kept is not null);   // tablet hiç bağlanmazsa da süre işler
            UpdateDeckActive();
        }
        finally { _gate.Release(); }
        if (closing is not null) await closing.CloseAsync("Ses başka tablete geçti");
        log?.Invoke($"Ses: '{deviceName}' seçildi ({mode}).");
        StateChanged?.Invoke();
    }

    public Task ReleaseAsync() => EndDeckAsync(_ => true, "Ses PC'ye verildi");

    /// <summary>Cihaz Deck modundan çıktı ya da kontrol izni kalktı.</summary>
    /// <param name="toMonitor">Monitör moduna geçiyor: "yalnız tablet" seçimi, yayını başlayana kadar en çok <see cref="AudioHold.Grace"/> korunur.</param>
    public async Task LeaveDeckAsync(string deviceId, bool toMonitor)
    {
        if (!toMonitor || _hold.Mode != SessionAudio.Tablet)
        {
            await EndDeckAsync(d => d.DeviceId == deviceId, "Cihaz ayarları değişti");
            return;
        }
        IDeckAudioSession? closing;
        await _gate.WaitAsync();
        try
        {
            if (_deck is not { } d || d.DeviceId != deviceId) return;
            closing = d.Session;
            _deck = d with { Session = null, Leaving = true };
            _hold.Update(true, false);
            UpdateDeckActive();
        }
        finally { _gate.Release(); }
        if (closing is not null) await closing.CloseAsync("Cihaz monitör moduna geçti");
    }

    async Task EndDeckAsync(Func<DeckListener, bool> which, string reason)
    {
        IDeckAudioSession? closing;
        await _gate.WaitAsync();
        try
        {
            if (_deck is not { } d || !which(d)) return;
            closing = DropDeck();
            _hold.Set(SessionAudio.Both);
            await Task.Run(silencer.Release);
        }
        finally { _gate.Release(); }
        if (closing is not null) await closing.CloseAsync(reason);
        log?.Invoke($"Ses: {reason}.");
        StateChanged?.Invoke();
    }

    public async Task<bool> AttachAsync(string deviceId, IDeckAudioSession session)
    {
        IDeckAudioSession? closing;
        await _gate.WaitAsync();
        try
        {
            if (_deck is not { Leaving: false } d || d.DeviceId != deviceId) return false;
            closing = d.Session;
            _deck = d with { Session = session };
            try { await Task.Run(() => Follow(_hold.Update(true, true))); }   // 30 sn'yi geçen kopmadan sonra yeniden susturur
            catch (InvalidOperationException ex)
            {
                _hold.Set(SessionAudio.Both);
                log?.Invoke($"Ses: {ex.Message}");
            }
            UpdateDeckActive();
        }
        finally { _gate.Release(); }
        if (closing is not null) await closing.CloseAsync("Yeni oturum açıldı");
        StateChanged?.Invoke();
        return true;
    }

    public async Task DetachAsync(IDeckAudioSession session, bool ended)
    {
        if (ended) { await EndDeckAsync(d => ReferenceEquals(d.Session, session), "Tablet sesi PC'ye verdi"); return; }
        await _gate.WaitAsync();
        try
        {
            if (_deck is not { } d || !ReferenceEquals(d.Session, session)) return;   // yerine yenisi geçti ya da ses alındı
            _deck = d with { Session = null };
            _hold.Update(true, false);
            UpdateDeckActive();
        }
        finally { _gate.Release(); }
        StateChanged?.Invoke();
    }
}

/// <summary>Tabletten gelen tek isteği ekran ve ses servislerine dağıtır.</summary>
public sealed class SessionControl : ISessionControl
{
    readonly ScreenSwitchService _screens;
    readonly AudioSwitchService _audio;
    readonly Func<SessionState, SessionState> _addNetwork;

    public event Action? StateChanged;

    /// <param name="addNetwork">PC'nin adreslerini ve Wi-Fi bit hızı tavanını ekler.</param>
    public SessionControl(ScreenSwitchService screens, AudioSwitchService audio, Func<SessionState, SessionState>? addNetwork = null)
    {
        (_screens, _audio, _addNetwork) = (screens, audio, addNetwork ?? (s => s));
        screens.StateChanged += () => StateChanged?.Invoke();
        audio.StateChanged += () => StateChanged?.Invoke();
    }

    public SessionState StateFor(string deviceId, bool allowed) => _addNetwork(_audio.AddTo(_screens.StateFor(deviceId, allowed), deviceId, allowed));

    public async Task SetAsync(string deviceId, SessionSet request)
    {
        if (request.Display is not null) await _screens.SetAsync(deviceId, request);
        if (request.Audio is { } audio) await _audio.SetAsync(deviceId, audio);
    }
}
