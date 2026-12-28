using MyG.MobileMonitor.Audio;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Screens;
using Xunit;

namespace MyG.MobileMonitor.Tests;

sealed class FakeAudioDevices : IAudioDevices
{
    public const string Speaker = "speaker", Headset = "headset", Cable = "cable";

    public readonly Dictionary<string, bool> Muted = new() { [Speaker] = false };   // bağlı gerçek çıkışlar
    public bool HasCable;
    public string? Default = Speaker;
    /// <summary>Susturulunca loopback'i de susan aygıtlar.</summary>
    public readonly HashSet<string> SilentLoopback = new();
    public bool ToneFails;
    public int Tones;

    public IReadOnlyList<AudioOutput> GetOutputs() =>
        [.. Muted.Keys.Select(id => new AudioOutput(id, id, false, false)), .. HasCable ? [new AudioOutput(Cable, Cable, true, true)] : Array.Empty<AudioOutput>()];
    public string? GetDefaultId() => Default;
    public bool? GetMuted(string id) => Muted.TryGetValue(id, out var m) ? m : null;
    public bool SetMuted(string id, bool muted)
    {
        if (!Muted.ContainsKey(id)) return false;
        Muted[id] = muted;
        return true;
    }
    public bool MoveDefault(string from, string to)
    {
        if (Default == from) Default = to;
        return true;
    }
    public bool SetDefault(string id)
    {
        if (GetOutputs().All(o => o.Id != id)) return false;
        Default = id;
        return true;
    }
    public bool? HearsTone(string id)
    {
        Tones++;
        return ToneFails ? null : !(Muted[id] && SilentLoopback.Contains(id));
    }
}

public sealed class AudioHoldTests
{
    readonly ManualTime _time = new(DateTimeOffset.UnixEpoch);
    readonly AudioHold _hold;
    public AudioHoldTests() => _hold = new AudioHold(_time);

    bool After(int seconds, bool streaming, bool alive = true) { _time.Now += TimeSpan.FromSeconds(seconds); return _hold.Update(alive, streaming); }

    [Fact]
    public void Only_tablet_mode_silences_the_pc()
    {
        Assert.False(After(0, true));
        _hold.Set(SessionAudio.Pc);
        Assert.False(After(0, true));
        _hold.Set(SessionAudio.Tablet);
        Assert.True(After(0, true));
    }

    [Fact]
    public void Pc_sound_returns_after_30_seconds_and_the_choice_survives_a_short_absence()
    {
        _hold.Set(SessionAudio.Tablet);
        Assert.True(After(0, false));
        Assert.True(After(29, false));
        Assert.False(After(1, false));
        Assert.Equal(SessionAudio.Tablet, _hold.Mode);
        Assert.True(After(300, true));                 // geri geldi
        Assert.True(After(5, false));                  // süre baştan başlar
        Assert.False(After(600, false));
        Assert.Equal(SessionAudio.Both, _hold.Mode);
        Assert.False(After(0, true));
    }

    [Fact]
    public void Finished_session_forgets_at_once()
    {
        _hold.Set(SessionAudio.Tablet);
        Assert.False(After(0, false, alive: false));
        Assert.Equal(SessionAudio.Both, _hold.Mode);
    }
}

public sealed class SpeakerSilencerTests : IDisposable
{
    const string Speaker = FakeAudioDevices.Speaker, Headset = FakeAudioDevices.Headset, Cable = FakeAudioDevices.Cable;

    readonly TempDir _dir = new();
    readonly FakeAudioDevices _dev = new();
    readonly SpeakerSilencer _s;
    public SpeakerSilencerTests() => _s = New();
    public void Dispose() => _dir.Dispose();

    /// <summary>Aynı dosyayla yeni nesne: programın çöküp yeniden açılması.</summary>
    SpeakerSilencer New() => new(_dev, _dir.File("audio.json"));

    [Fact]
    public void Speaker_is_muted_and_released()
    {
        Assert.Equal(SilenceResult.Silent, _s.Enforce());
        Assert.Equal(SilenceResult.Silent, _s.Enforce());
        Assert.True(_dev.Muted[Speaker]);
        _s.Release();
        Assert.False(_dev.Muted[Speaker]);
    }

    [Fact]
    public void Device_muted_by_the_user_stays_muted()
    {
        _dev.Muted[Speaker] = true;
        Assert.Equal(SilenceResult.Silent, _s.Enforce());
        _s.Release();
        Assert.True(_dev.Muted[Speaker]);
        New().RestorePending();
        Assert.True(_dev.Muted[Speaker]);
    }

    [Fact]
    public void User_unmuting_is_respected()
    {
        _s.Enforce();
        _dev.Muted[Speaker] = false;
        Assert.Equal(SilenceResult.UserUnmuted, _s.Enforce());
        Assert.False(_dev.Muted[Speaker]);
        _dev.Muted[Speaker] = true;                    // sonra kendisi susturdu: artık bizim değil
        _s.Release();
        New().RestorePending();
        Assert.True(_dev.Muted[Speaker]);
    }

    [Fact]
    public void New_output_is_muted_and_the_old_one_released()
    {
        _s.Enforce();
        _dev.Muted[Headset] = false;
        _dev.Default = Headset;
        Assert.Equal(SilenceResult.Silent, _s.Enforce());
        Assert.Equal((false, true), (_dev.Muted[Speaker], _dev.Muted[Headset]));
        _s.Release();
        Assert.False(_dev.Muted[Headset]);
    }

    [Fact]
    public void Unplugged_device_is_released_when_it_comes_back()
    {
        _dev.Muted[Headset] = false;
        _dev.Default = Headset;
        _s.Enforce();
        _dev.Muted.Remove(Headset);                    // çekildi; Windows susturmayı aygıtta hatırlar
        _dev.Default = Speaker;
        _s.Enforce();
        _s.Release();
        Assert.False(_dev.Muted[Speaker]);
        _s.RestorePending();
        _dev.Muted[Headset] = true;
        _s.RestorePending();
        Assert.False(_dev.Muted[Headset]);
    }

    [Fact]
    public void Crash_is_repaired_on_the_next_start()
    {
        _s.Enforce();
        var next = New();
        next.RestorePending();
        Assert.False(_dev.Muted[Speaker]);
        _dev.Muted[Speaker] = true;                    // düzeltme bir kez yapılır
        New().RestorePending();
        Assert.True(_dev.Muted[Speaker]);
    }

    [Fact]
    public void Virtual_device_becomes_the_default_without_muting()
    {
        _dev.HasCable = true;
        Assert.Equal(SilenceResult.Silent, _s.Enforce());
        Assert.Equal((Cable, false), (_dev.Default, _dev.Muted[Speaker]));
        New().RestorePending();                        // çökme
        Assert.Equal(Speaker, _dev.Default);
    }

    [Fact]
    public void Virtual_device_follows_a_new_output_and_returns_to_it()
    {
        _dev.HasCable = true;
        _s.Enforce();
        _dev.Muted[Headset] = false;
        _dev.Default = Headset;
        _s.Enforce();
        Assert.Equal(Cable, _dev.Default);
        _s.Release();
        Assert.Equal(Headset, _dev.Default);
    }

    [Fact]
    public void Tablet_mode_is_not_offered_when_the_loopback_goes_silent()
    {
        _dev.SilentLoopback.Add(Speaker);
        Assert.False(_s.CanSilence());
        Assert.False(_dev.Muted[Speaker]);             // ölçümden sonra eski hali
        Assert.Equal(SilenceResult.Unsupported, _s.Enforce());
        Assert.False(_dev.Muted[Speaker]);
        Assert.Equal(2, _dev.Tones);                   // sonuç hatırlanır
    }

    [Fact]
    public void Failed_measurement_is_retried_a_few_times_only()
    {
        _dev.ToneFails = true;
        for (int i = 0; i < 10; i++) Assert.False(_s.CanSilence());
        Assert.Equal(3, _dev.Tones);
    }

    [Fact]
    public void Successful_measurement_is_remembered_across_starts()
    {
        Assert.True(_s.CanSilence());
        Assert.False(_dev.Muted[Speaker]);
        int tones = _dev.Tones;
        Assert.True(New().CanSilence());
        Assert.Equal(tones, _dev.Tones);
    }

    [Fact]
    public void Nothing_is_muted_when_the_record_cannot_be_written()
    {
        Assert.True(_s.CanSilence());
        Directory.CreateDirectory(_dir.File("audio.json.tmp"));   // yazmayı engeller
        Assert.Throws<InvalidOperationException>(() => _s.Enforce());
        Assert.False(_dev.Muted[Speaker]);
    }

    [Fact]
    public void Closed_silencer_never_mutes_again()
    {
        _s.Enforce();
        _s.Close();
        Assert.False(_dev.Muted[Speaker]);
        Assert.Equal(SilenceResult.Unsupported, _s.Enforce());
        Assert.False(_dev.Muted[Speaker]);
    }

    [Fact]
    public void Corrupt_record_is_ignored()
    {
        File.WriteAllText(_dir.File("audio.json"), "{bozuk");
        Assert.Equal(SilenceResult.Silent, New().Enforce());
    }

    [Fact]
    public void Software_outputs_are_listed_but_only_known_ones_count_as_silent()
    {
        static (bool, bool) Kind(string name, string adapter, string bus) => AudioOutput.Classify("x", name, adapter, bus) is var o ? (o.IsVirtual, o.IsSilent) : default;
        Assert.Equal((false, false), Kind("Hoparlör (Realtek)", "Realtek(R) Audio", "HDAUDIO"));
        Assert.Equal((true, true), Kind("Hoparlör (Steam Streaming Speakers)", "Steam Streaming Speakers", "ROOT"));
        Assert.Equal((true, false), Kind("Voicemeeter Input", "VB-Audio Voicemeeter VAIO", "ROOT"));
    }
}

public sealed class AudioSwitchServiceTests : IDisposable
{
    const string Speaker = FakeAudioDevices.Speaker;

    sealed class FakeEngine : IDisplayEngine
    {
        public string Session = "V";
        public HashSet<string> Streaming = ["A"];
        public bool Hangs;
        public Task<EngineDisplay?> GetDisplayAsync(CancellationToken ct = default) => Task.FromResult<EngineDisplay?>(new(Session, "", Session, Streaming.Count));
        public Task SelectDisplayAsync(string name, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlySet<string>> GetStreamingDevicesAsync(CancellationToken ct = default) =>
            Hangs ? Task.FromException<IReadOnlySet<string>>(new TaskCanceledException()) : Task.FromResult<IReadOnlySet<string>>(Streaming.ToHashSet());
    }

    readonly TempDir _dir = new();
    readonly ManualTime _time = new(DateTimeOffset.UnixEpoch);
    readonly FakeAudioDevices _dev = new();
    readonly FakeEngine _engine = new();
    readonly AudioSwitchService _svc;
    bool _dedicated;

    public AudioSwitchServiceTests() => _svc = new(() => _engine, new SpeakerSilencer(_dev, _dir.File("audio.json")), () => _dedicated, _time);
    public void Dispose() => _dir.Dispose();

    SessionState State(string id = "A", bool allowed = true) => _svc.AddTo(new(SessionDisplay.Extend, null, [], true), id, allowed);

    async Task TickAsync(int seconds) { _time.Now += TimeSpan.FromSeconds(seconds); await _svc.TickAsync(); }

    [Fact]
    public async Task Modes_are_offered_only_to_a_permitted_streaming_device()
    {
        await TickAsync(0);
        Assert.Equal([SessionAudio.Pc, SessionAudio.Tablet, SessionAudio.Both], State().AudioModes!);
        Assert.Equal(SessionAudio.Both, State().Audio);
        Assert.Empty(State(allowed: false).AudioModes!);
        Assert.Empty(State("B").AudioModes!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("B", SessionAudio.Tablet));
        Assert.False(_dev.Muted[Speaker]);
    }

    [Fact]
    public async Task Tablet_mode_mutes_and_other_modes_release()
    {
        await _svc.SetAsync("A", SessionAudio.Tablet);
        Assert.True(_dev.Muted[Speaker]);
        await _svc.SetAsync("A", SessionAudio.Pc);
        Assert.False(_dev.Muted[Speaker]);
        Assert.Equal(SessionAudio.Pc, State().Audio);
    }

    [Fact]
    public async Task Unsupported_output_hides_and_refuses_tablet_mode()
    {
        _dev.SilentLoopback.Add(Speaker);
        await TickAsync(0);
        Assert.Equal([SessionAudio.Pc, SessionAudio.Both], State().AudioModes!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("A", SessionAudio.Tablet));
        Assert.Equal((SessionAudio.Both, false), (State().Audio, _dev.Muted[Speaker]));
    }

    [Fact]
    public async Task Dedicated_tablet_device_leaves_the_speaker_alone()
    {
        _dedicated = true;
        await TickAsync(0);
        Assert.Equal([SessionAudio.Pc, SessionAudio.Both], State().AudioModes!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("A", SessionAudio.Tablet));
        Assert.Equal(0, _dev.Tones);
    }

    [Fact]
    public async Task Lost_tablet_gives_the_sound_back_and_returning_takes_it_again()
    {
        await _svc.SetAsync("A", SessionAudio.Tablet);
        _engine.Streaming = [];
        await TickAsync(3);
        Assert.True(_dev.Muted[Speaker]);
        await TickAsync(30);
        Assert.False(_dev.Muted[Speaker]);
        _engine.Streaming = ["A"];
        await TickAsync(3);
        Assert.Equal((SessionAudio.Tablet, true), (State().Audio, _dev.Muted[Speaker]));
    }

    [Fact]
    public async Task Hanging_engine_does_not_keep_the_pc_silent()
    {
        await _svc.SetAsync("A", SessionAudio.Tablet);
        _engine.Hangs = true;
        await TickAsync(3);
        await TickAsync(30);
        Assert.False(_dev.Muted[Speaker]);
    }

    [Fact]
    public async Task Finished_stream_restores_at_once()
    {
        await _svc.SetAsync("A", SessionAudio.Tablet);
        (_engine.Session, _engine.Streaming) = ("", []);
        await TickAsync(0);
        Assert.Equal((SessionAudio.Both, false), (_svc.Mode, _dev.Muted[Speaker]));
    }

    [Fact]
    public async Task User_unmuting_switches_to_both_and_tablet_can_be_chosen_again()
    {
        await _svc.SetAsync("A", SessionAudio.Tablet);
        _dev.Muted[Speaker] = false;
        await TickAsync(3);
        Assert.Equal((SessionAudio.Both, false), (State().Audio, _dev.Muted[Speaker]));
        await _svc.SetAsync("A", SessionAudio.Tablet);
        _dev.Muted[Speaker] = false;                   // yoklamadan önce yeniden istendi
        await _svc.SetAsync("A", SessionAudio.Tablet);
        Assert.True(_dev.Muted[Speaker]);
    }

    [Fact]
    public async Task Disconnect_waits_for_the_other_tablet()
    {
        _engine.Streaming = ["A", "B"];
        await _svc.SetAsync("A", SessionAudio.Tablet);
        await _svc.EndAsync("A");
        Assert.True(_dev.Muted[Speaker]);
        _engine.Streaming = ["B"];
        await TickAsync(3);
        await _svc.EndAsync("B");
        Assert.Equal((SessionAudio.Both, false), (_svc.Mode, _dev.Muted[Speaker]));
    }

    [Fact]
    public async Task Stopping_or_closing_restores()
    {
        await _svc.SetAsync("A", SessionAudio.Tablet);
        await _svc.ResetAsync();
        Assert.False(_dev.Muted[Speaker]);
        await _svc.SetAsync("A", SessionAudio.Tablet);
        _svc.Shutdown();
        Assert.False(_dev.Muted[Speaker]);
        await TickAsync(3);
        Assert.False(_dev.Muted[Speaker]);
    }
}
