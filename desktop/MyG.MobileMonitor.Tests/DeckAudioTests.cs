using MyG.MobileMonitor.Audio;
using MyG.MobileMonitor.Deck;
using MyG.MobileMonitor.Deck.Commands;
using Xunit;

namespace MyG.MobileMonitor.Tests;

sealed class FakeSessions : IAudioSessions
{
    public List<MixerSession> List = [];
    public bool NoOutput;

    public void Add(string app, bool muted = false, double peak = 0, double volume = 1, string output = "speaker", int run = 1) =>
        List.Add(new($"{output}/{app}/{run}", $"{output}/{app}", app, app, volume, muted, peak, output == "speaker"));

    public bool Muted(string app) => List.Single(s => s.App == app).Muted;

    public IReadOnlyList<MixerSession>? Update(Func<MixerSession, SessionChange?>? change = null)
    {
        if (NoOutput) return null;
        List = List.Select(s => change?.Invoke(s) is { } c ? s with { Volume = c.Volume ?? s.Volume, Muted = c.Muted ?? s.Muted } : s).ToList();
        return List.ToList();
    }
}

public sealed class AudioMixerTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly ManualTime _time = new(DateTimeOffset.UnixEpoch);
    readonly FakeSessions _s = new();
    readonly AudioMixer _m;
    public AudioMixerTests() => _m = New();
    public void Dispose() => _dir.Dispose();

    /// <summary>Aynı dosyayla yeni nesne: programın çöküp yeniden açılması.</summary>
    AudioMixer New() => new(_s, _dir.File("mixer.json"), _time);

    IEnumerable<string> Ids() => _m.List()!.Select(a => a.Id);
    void Peak(string app, double peak) => _s.List = _s.List.Select(s => s.App == app ? s with { Peak = peak } : s).ToList();

    [Fact]
    public void Same_app_on_several_outputs_is_one_row_and_changes_everywhere()
    {
        _s.Add("chrome", volume: 0.2);
        _s.Add("chrome", volume: 0.7, peak: 0.5, output: "headset");
        var a = _m.List()!.Single();
        Assert.Equal((70, false, 50, true), (a.Volume, a.Muted, a.Level, a.Active));   // düzey, sesi duyulan çıkışınki
        _m.SetVolume("chrome", 40);
        Assert.All(_s.List, s => Assert.Equal(0.4, s.Volume));
        _m.ToggleMute("chrome");
        Assert.All(_s.List, s => Assert.True(s.Muted));
        Assert.Throws<InvalidOperationException>(() => _m.SetVolume("yok", 10));
    }

    [Fact]
    public void Audible_apps_come_first_and_short_pauses_do_not_reorder()
    {
        _s.Add("a"); _s.Add("system"); _s.Add("z", peak: 0.4);
        Assert.Equal(["z", "a", "system"], Ids());
        Peak("z", 0);
        _time.Now += TimeSpan.FromSeconds(2);
        Assert.Equal(["z", "a", "system"], Ids());
        _time.Now += TimeSpan.FromSeconds(2);
        Assert.Equal(["a", "z", "system"], Ids());
    }

    [Fact]
    public void Row_stays_for_30_seconds_after_the_session_ends()
    {
        _s.Add("chrome", peak: 0.4);
        _m.List();
        _s.List.Clear();
        _time.Now += TimeSpan.FromSeconds(29);
        var a = _m.List()!.Single();
        Assert.Equal((false, 0), (a.Active, a.Level));
        _time.Now += TimeSpan.FromSeconds(1);
        Assert.Empty(_m.List()!);
    }

    [Fact]
    public void Missing_output_is_reported()
    {
        _s.NoOutput = true;
        Assert.Null(_m.List());
        Assert.Throws<InvalidOperationException>(() => _m.ToggleSolo("chrome", null));
    }

    [Fact]
    public void Solo_mutes_the_others_and_the_second_press_restores_exactly()
    {
        _s.Add("chrome", muted: true); _s.Add("spotify"); _s.Add("teams", muted: true); _s.Add("system");
        _m.ToggleSolo("chrome", null);
        Assert.Equal([false, true, true, true], _s.List.Select(s => s.Muted));
        Assert.Equal("chrome", _m.List()!.Single(a => a.Solo).Id);
        _m.ToggleSolo("chrome", null);
        Assert.Equal([true, false, true, false], _s.List.Select(s => s.Muted));
        Assert.DoesNotContain(_m.List()!, a => a.Solo);
    }

    [Fact]
    public void Solo_moves_to_another_app_without_losing_the_original_state()
    {
        _s.Add("chrome"); _s.Add("spotify"); _s.Add("teams", muted: true);
        _m.ToggleSolo("chrome", null);
        _m.ToggleSolo("spotify", null);
        Assert.Equal([true, false, true], _s.List.Select(s => s.Muted));
        _m.Release();
        Assert.Equal([false, false, true], _s.List.Select(s => s.Muted));
    }

    [Fact]
    public void App_started_during_solo_is_muted_too()
    {
        _s.Add("chrome");
        _m.ToggleSolo("chrome", null);
        _s.Add("spotify");
        _m.Tick();
        Assert.True(_s.Muted("spotify"));
        _m.Release();
        Assert.False(_s.Muted("spotify"));
    }

    [Fact]
    public void What_the_user_changes_during_solo_is_kept()
    {
        _s.Add("chrome"); _s.Add("spotify"); _s.Add("teams", muted: true);
        _m.ToggleSolo("chrome", null);
        _m.SetVolume("teams", 50);                     // sesini açtı
        _m.ToggleMute("spotify");
        _m.ToggleMute("spotify");                      // açıp yeniden susturdu
        _m.List();
        Assert.Equal([false, true, false], _s.List.Select(s => s.Muted));
        _m.Release();
        Assert.Equal([false, true, false], _s.List.Select(s => s.Muted));
    }

    [Fact]
    public void Only_the_connection_that_started_solo_ends_it()
    {
        _s.Add("chrome"); _s.Add("spotify");
        var x = new DeckCommandExecutor(new DeckShortcutStore(_dir.File("s.json")), mixer: _m);
        object tablet = new(), phone = new();
        x.Execute(new("mixer.solo", null, "chrome"), tablet);
        x.Closed(phone);
        Assert.True(_s.Muted("spotify"));
        x.Closed(tablet);
        Assert.False(_s.Muted("spotify"));
    }

    [Fact]
    public void Crash_is_repaired_on_the_next_start_once()
    {
        _s.Add("chrome"); _s.Add("spotify");
        _m.ToggleSolo("chrome", null);
        New().Tick();
        Assert.False(_s.Muted("spotify"));
        _s.List = _s.List.Select(s => s with { Muted = true }).ToList();
        New().Tick();
        Assert.True(_s.Muted("spotify"));
    }

    [Fact]
    public void App_closed_during_solo_is_restored_when_it_returns()
    {
        _s.Add("chrome"); _s.Add("spotify");
        _m.ToggleSolo("chrome", null);
        _s.List.RemoveAll(s => s.App == "spotify");
        _m.Release();
        _s.Add("spotify", muted: true, run: 2);        // Windows susturmayı hatırlar
        _m.Tick();
        Assert.False(_s.Muted("spotify"));
    }

    [Fact]
    public void Nothing_is_muted_when_the_record_cannot_be_written()
    {
        _s.Add("chrome"); _s.Add("spotify");
        var blocker = Directory.CreateDirectory(_dir.File("mixer.json.tmp"));
        Assert.Throws<InvalidOperationException>(() => _m.ToggleSolo("chrome", null));
        Assert.False(_s.Muted("spotify"));
        blocker.Delete();
        _m.ToggleSolo("chrome", null);
        Assert.True(_s.Muted("spotify"));
    }

    [Fact]
    public void Closing_restores_and_refuses_new_solo()
    {
        _s.Add("chrome"); _s.Add("spotify");
        _m.ToggleSolo("chrome", null);
        _m.Close();
        Assert.False(_s.Muted("spotify"));
        Assert.Throws<InvalidOperationException>(() => _m.ToggleSolo("chrome", null));
    }
}

public sealed class DeckOutputsTests : IDisposable
{
    const string Speaker = FakeAudioDevices.Speaker, Headset = FakeAudioDevices.Headset;

    readonly TempDir _dir = new();
    readonly FakeAudioDevices _dev = new() { Muted = { [Headset] = false } };
    readonly DeckOutputs _o;
    public DeckOutputsTests() => _o = New();
    public void Dispose() => _dir.Dispose();
    DeckOutputs New() => new(_dev, _dir.File("o.json"));

    [Fact]
    public void Selecting_changes_the_default_and_only_listed_ids_are_accepted()
    {
        Assert.Equal(Speaker, _o.List().Single(o => o.Selected).Id);
        _o.Select(Headset);
        Assert.Equal(Headset, _o.List().Single(o => o.Selected).Id);
        Assert.Throws<InvalidOperationException>(() => _o.Select("yok"));
        _dev.Muted.Remove(Speaker);                    // çekildi
        Assert.Throws<InvalidOperationException>(() => _o.Select(Speaker));
        Assert.Equal(Headset, _dev.Default);
    }

    [Fact]
    public void Hidden_output_is_refused_and_listed_only_while_in_use()
    {
        _o.SetHidden(Headset, true);
        Assert.Equal([Speaker], New().List().Select(o => o.Id));
        Assert.Throws<InvalidOperationException>(() => _o.Select(Headset));
        _dev.Default = Headset;                        // Windows'tan seçildi
        Assert.Equal([Speaker, Headset], _o.List().Select(o => o.Id));
        Assert.Equal([false, true], _o.List().Select(o => o.Hidden));
        _o.SetHidden(Headset, false);
        _dev.Default = Speaker;
        Assert.Equal(2, New().List().Count);
    }

    [Theory]
    [InlineData("Hoparlör (Realtek(R) Audio)", "Hoparlör")] [InlineData("Speakers (2- USB Audio Device)", "Speakers")]
    [InlineData("Kulaklık (WH-1000XM4)", "WH-1000XM4")] [InlineData("LG TV (NVIDIA High Definition Audio)", "LG TV")]
    [InlineData("Hoparlör", "Hoparlör")] [InlineData("Voicemeeter Input (VB-Audio Voicemeeter VAIO)", "Voicemeeter Input")]
    public void Names_are_shortened(string full, string expected) => Assert.Equal(expected, OutputNames.Simplify([full]).Single());

    [Fact]
    public void Repeated_names_are_told_apart()
    {
        Assert.Equal(["Hoparlör · Realtek Audio", "Hoparlör · USB Audio Device", "LG TV"],
            OutputNames.Simplify(["Hoparlör (Realtek(R) Audio)", "Hoparlör (USB Audio Device)", "LG TV (NVIDIA High Definition Audio)"]));
        Assert.Equal(["Hoparlör · USB Audio Device 1", "Hoparlör · USB Audio Device 2"], OutputNames.Simplify(["Hoparlör (USB Audio Device)", "Hoparlör (2- USB Audio Device)"]));
    }

    [Theory]
    [InlineData("HDAUDIO", 1, AudioOutputKind.Speaker)] [InlineData("USB", 5, AudioOutputKind.Headphones)] [InlineData("HDAUDIO", 9, AudioOutputKind.Hdmi)]
    [InlineData("BTHENUM", 3, AudioOutputKind.Bluetooth)] [InlineData("ROOT", null, AudioOutputKind.Speaker)]
    public void Kind_comes_from_the_bus_and_form(string bus, int? form, AudioOutputKind kind) => Assert.Equal(kind, AudioOutput.KindOf(bus, form));
}
