using System.Net.Http;
using System.Text.Json;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Screens;

namespace MyG.MobileMonitor.Audio;

/// <summary>
/// Sesin yönü: PC, tablet ya da ikisi. PC'nin hoparlörü tek olduğu için seçim bütün tabletlere ortaktır.
/// "PC" seçeneğinde tablet kendi çıkışını kısar; ses akışı hiçbir seçenekte kesilmez.
/// </summary>
/// <param name="dedicated">"Tablet ses cihazı" seçili ve bağlı: motor yalnız onu yakalar, PC hoparlörünü susturmanın anlamı yoktur.</param>
public sealed class AudioSwitchService(Func<IDisplayEngine?> engine, SpeakerSilencer silencer, Func<bool> dedicated, TimeProvider? time = null, Action<string>? log = null)
{
    readonly AudioHold _hold = new(time ?? TimeProvider.System);
    readonly SemaphoreSlim _gate = new(1, 1);
    volatile IReadOnlySet<string> _streaming = new HashSet<string>();
    volatile IReadOnlyList<SessionAudio> _modes = [];

    public event Action? StateChanged;

    public SessionAudio Mode => _hold.Mode;

    /// <summary>Cihaza gönderilecek duruma ses alanlarını ekler.</summary>
    public SessionState AddTo(SessionState s, string deviceId, bool allowed) =>
        s with { Audio = _hold.Mode, AudioModes = allowed && _streaming.Contains(deviceId) ? _modes.ToList() : [] };

    public async Task SetAsync(string deviceId, SessionAudio mode)
    {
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
                else
                {
                    var r = silencer.Enforce();
                    if (r == SilenceResult.UserUnmuted) r = silencer.Enforce();   // kullanıcı açmıştı, şimdi yeniden istendi
                    if (r != SilenceResult.Silent) throw new InvalidOperationException("Bu ses çıkışı susturulunca tablete de ses gitmiyor.");
                }
                _hold.Set(mode);
                _modes = Modes();
            });
        }
        finally { _gate.Release(); }
        log?.Invoke($"Ses: {mode}.");
        StateChanged?.Invoke();
    }

    IReadOnlyList<SessionAudio> Modes() =>
        !dedicated() && silencer.CanSilence() ? [SessionAudio.Pc, SessionAudio.Tablet, SessionAudio.Both] : [SessionAudio.Pc, SessionAudio.Both];

    /// <summary>Düzenli yoklama (birkaç saniyede bir): kopma süresi, çıkış aygıtı değişimi ve kullanıcının susturmayı kaldırması.</summary>
    public async Task TickAsync()
    {
        if (engine() is not { } e || !await _gate.WaitAsync(0)) return;   // değişiklik sürüyor
        try
        {
            var (alive, streaming) = await ObserveAsync(e);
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
        }
        finally
        {
            _gate.Release();
            StateChanged?.Invoke();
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
            if (_streaming.Any(id => id != deviceId)) return;
            await Task.Run(silencer.Release);
            _hold.Set(SessionAudio.Both);
        }
        finally { _gate.Release(); }
        StateChanged?.Invoke();
    }

    /// <summary>Paylaşım kapandı ya da motor durdu.</summary>
    public async Task ResetAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await Task.Run(silencer.Release);
            _hold.Set(SessionAudio.Both);
            _streaming = new HashSet<string>();
            _modes = [];
        }
        finally { _gate.Release(); }
        StateChanged?.Invoke();
    }

    public void RestorePending() => silencer.RestorePending();

    /// <summary>Program kapanırken: beklemeden geri açar, sonraki susturmaları engeller.</summary>
    public void Shutdown() => silencer.Close();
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
