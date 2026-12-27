using System.Text;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Screens;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class WindowLayoutTests
{
    static ScreenArea Screen(string id, int x, int y, int w, int h, double scale = 1, int taskbar = 40) =>
        new(id, new(x, y, w, h), new(x, y, w, h - taskbar), x == 0, scale);

    static readonly ScreenArea Tablet = Screen("T", 1920, 0, 1340, 800), Main = Screen("M", 0, 0, 1920, 1080), Small = Screen("S", -1024, 100, 1024, 600);

    static void AssertInside(PixelRect r, ScreenArea s) =>
        Assert.True(r.X >= s.Work.X && r.Y >= s.Work.Y && r.Right <= s.Work.Right && r.Bottom <= s.Work.Bottom, $"{r} dışarıda: {s.Work}");

    [Fact]
    public void Window_keeps_size_and_relative_position()
    {
        Assert.Equal(new PixelRect(0, 0, 800, 600), WindowLayout.Place(new(1920, 0, 800, 600), Tablet, Main));                 // sol üst
        Assert.Equal(new PixelRect(1120, 440, 800, 600), WindowLayout.Place(new(1920 + 540, 160, 800, 600), Tablet, Main));    // sağ alt
    }

    [Theory]
    [InlineData(1920, 0, 1340, 760)] [InlineData(1700, -50, 900, 500)] [InlineData(2900, 700, 900, 500)] [InlineData(1900, -20, 1500, 900)]
    public void Window_always_fits_the_target(int x, int y, int w, int h)
    {
        AssertInside(WindowLayout.Place(new(x, y, w, h), Tablet, Main), Main);
        AssertInside(WindowLayout.Place(new(x, y, w, h), Tablet, Small), Small);
        AssertInside(WindowLayout.Place(new(x, y, w, h), Tablet, Main with { Scale = 2.5 }), Main);
    }

    [Fact]
    public void Size_follows_the_scale_difference() =>
        Assert.Equal((600, 450), (WindowLayout.Place(new(1920, 0, 400, 300), Tablet, Main with { Scale = 1.5 }) is var r ? r.Width : 0, r.Height));

    [Fact]
    public void Window_returns_to_its_old_place_even_if_the_screen_moved()
    {
        var w = new MovedWindow(1, 2, new(2000, 50, 640, 480), false, Tablet, new(80, 60, 640, 480));
        Assert.Equal(w.Original, WindowLayout.Back(w, Tablet));
        Assert.Equal(w.Original with { X = 80 - 1340 }, WindowLayout.Back(w, Screen("T", -1340, 0, 1340, 800)));
        var rotated = Screen("T", 1920, 0, 600, 960);
        AssertInside(WindowLayout.Back(w, rotated), rotated);
    }

    [Fact]
    public void Only_windows_the_user_left_alone_are_restored()
    {
        var w = new MovedWindow(1, 2, new(2000, 50, 640, 480), false, Tablet, new(80, 60, 640, 480));
        Assert.True(WindowLayout.IsUntouched(w, w.Placed, false));
        Assert.True(WindowLayout.IsUntouched(w, new(81, 59, 640, 482), false));
        Assert.False(WindowLayout.IsUntouched(w, new(180, 60, 640, 480), false));
        Assert.False(WindowLayout.IsUntouched(w, new(80, 60, 700, 480), false));
        Assert.False(WindowLayout.IsUntouched(w, w.Placed, true));
        Assert.False(WindowLayout.IsUntouched(w, null, false));
    }

    [Fact]
    public void Cursor_moves_only_from_the_hidden_screen()
    {
        Assert.Equal((960, 540), WindowLayout.MoveCursor(1920 + 670, 400, Tablet.Bounds, Main.Bounds));
        Assert.Null(WindowLayout.MoveCursor(100, 100, Tablet.Bounds, Main.Bounds));
    }
}

public sealed class MirrorHoldTests
{
    readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
    readonly MirrorHold _hold;
    public MirrorHoldTests() => _hold = new MirrorHold(_time);

    bool After(TimeSpan t, params string[] streaming) { _time.Now += t; return _hold.ShouldEnd(new(true, true, true, streaming.ToHashSet())); }

    [Fact]
    public void Extended_never_ends() => Assert.False(_hold.ShouldEnd(new(false, false, false, new HashSet<string>())));

    [Fact]
    public void Short_disconnect_keeps_the_screen_and_restarts_the_clock()
    {
        _hold.Begin("A", "M");
        Assert.False(After(TimeSpan.FromHours(5), "A"));
        Assert.False(After(TimeSpan.Zero));
        Assert.False(After(TimeSpan.FromSeconds(594)));
        Assert.False(After(TimeSpan.FromMinutes(1), "A"));       // geri geldi
        Assert.False(After(TimeSpan.Zero));
        Assert.False(After(TimeSpan.FromSeconds(594)));
        Assert.Equal(("A", "M"), (_hold.Owner, _hold.Screen));
        Assert.True(After(TimeSpan.FromSeconds(6)));
        Assert.True(After(TimeSpan.Zero));                       // dönüş başarısızsa yine istenir
        _hold.End();
        Assert.False(After(TimeSpan.Zero));
    }

    [Fact]
    public void Another_tablet_gets_its_extra_screen_when_the_owner_is_away()
    {
        _hold.Begin("A", "M");
        Assert.False(After(TimeSpan.Zero, "A", "B"));
        Assert.True(After(TimeSpan.Zero, "B"));
    }

    [Fact]
    public void Ended_session_or_dropped_selection_ends_at_once()
    {
        _hold.Begin("A", "M");
        Assert.True(_hold.ShouldEnd(new(false, true, true, new HashSet<string> { "A" })));
        Assert.True(_hold.ShouldEnd(new(true, false, true, new HashSet<string> { "A" })));
    }

    [Fact]
    public void Unplugged_screen_ends_after_a_short_grace()
    {
        bool Gone(int seconds, bool present) { _time.Now += TimeSpan.FromSeconds(seconds); return _hold.ShouldEnd(new(true, true, present, new HashSet<string> { "A" })); }
        _hold.Begin("A", "M");
        Assert.False(Gone(0, false));
        Assert.False(Gone(6, false));
        Assert.False(Gone(3, true));                             // kilit ekranı: geri geldi
        Assert.False(Gone(3, false));
        Assert.True(Gone(10, false));
    }
}

public sealed class SessionMessageTests
{
    static SessionSet Parse(string payload)
    {
        var json = """{"version":1,"messageId":"12345678-abcd","type":"session.set","timestampUtc":"2026-12-27T10:00:00Z","payload":""" + payload + "}";
        return DeckCodec.ReadPayload<SessionSet>(DeckCodec.Decode(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Set_message_is_parsed()
    {
        Assert.Equal(new SessionSet(SessionDisplay.Mirror), Parse("""{"display":"mirror"}"""));
        Assert.Equal(new SessionSet(SessionDisplay.Mirror, @"\\.\DISPLAY2"), Parse("""{"display":"mirror","screen":"\\\\.\\DISPLAY2"}"""));
        Assert.True(Parse("""{"display":"extend"}""").IsValid());
        Assert.Equal(new SessionSet(Audio: SessionAudio.Tablet), Parse("""{"audio":"tablet"}"""));
        Assert.True(Parse("""{"audio":"pc"}""").IsValid());
        Assert.True(Parse("""{"display":"mirror","audio":"both"}""").IsValid());
    }

    [Fact]
    public void Set_without_any_change_is_invalid()
    {
        Assert.False(Parse("{}").IsValid());
        Assert.False(Parse("""{"display":null}""").IsValid());
        Assert.False(Parse("""{"audio":"pc","screen":"M"}""").IsValid());
    }

    [Theory]
    [InlineData("""{"display":"clone"}""")] [InlineData("""{"display":1}""")] [InlineData("""{"audio":"speaker"}""")] [InlineData("""{"audio":2}""")]
    [InlineData("""{"display":"mirror","path":"x"}""")]
    public void Malformed_set_is_rejected(string payload) =>
        Assert.Equal(DeckErrorCodes.BadRequest, Assert.Throws<DeckProtocolException>(() => Parse(payload)).Code);

    [Fact]
    public void Screen_is_limited_and_only_for_mirror()
    {
        Assert.False(new SessionSet(SessionDisplay.Extend, "x").IsValid());
        Assert.False(new SessionSet(SessionDisplay.Mirror, "").IsValid());
        Assert.False(new SessionSet(SessionDisplay.Mirror, new string('x', 65)).IsValid());
    }

    [Fact]
    public void State_message_has_the_agreed_shape()
    {
        var json = Encoding.UTF8.GetString(DeckCodec.Encode(DeckMessageTypes.SessionState, new SessionState(SessionDisplay.Mirror, "M", [new("M", "Ekran 1", true)], true,
            SessionAudio.Tablet, [SessionAudio.Pc, SessionAudio.Tablet, SessionAudio.Both]), TimeProvider.System));
        Assert.Contains("""{"display":"mirror","screen":"M","screens":[{"id":"M","name":"Ekran 1","primary":true}],"canSwitch":true,"audio":"tablet","audioModes":["pc","tablet","both"]}""", json);
    }
}

public sealed class ScreenSwitchServiceTests
{
    const string Virtual = "V", Primary = "M", Second = "S";

    sealed class FakeEngine : IDisplayEngine
    {
        public string Session = Virtual, Selected = "", Captured = Virtual;
        public HashSet<string> Streaming = ["A"];
        /// <summary>Motorun açamadığı ekran: seçimi bırakır.</summary>
        public string? Unusable;
        public readonly List<string> Selections = new();
        public bool Old;

        public Task<EngineDisplay?> GetDisplayAsync(CancellationToken ct = default) =>
            Task.FromResult(Old ? null : new EngineDisplay(Session, Selected, Captured, Streaming.Count));
        public Task SelectDisplayAsync(string name, CancellationToken ct = default)
        {
            Selections.Add(name);
            Selected = name == Unusable ? "" : name;
            Captured = Selected.Length > 0 ? Selected : Session;
            return Task.CompletedTask;
        }
        public Task<IReadOnlySet<string>> GetStreamingDevicesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlySet<string>>(Streaming.ToHashSet());
    }

    sealed class FakeDesktop : IDesktop
    {
        public List<ScreenArea> Screens = [Area(Virtual, 1920, false), Area(Second, 4000, false), Area(Primary, 0, true)];
        public readonly List<string> Log = new();
        static ScreenArea Area(string id, int x, bool primary) => new(id, new(x, 0, 1920, 1080), new(x, 0, 1920, 1040), primary);
        public IReadOnlyList<ScreenArea> GetScreens() => Screens;
        public IReadOnlyList<MovedWindow> MoveWindows(ScreenArea from, ScreenArea to)
        {
            Log.Add($"move {from.Id}>{to.Id}");
            return [new(1, 1, new(2000, 0, 100, 100), false, from, new(80, 0, 100, 100))];
        }
        public void RestoreWindows(IReadOnlyList<MovedWindow> windows, ScreenArea to) => Log.Add($"restore {windows.Count}>{to.Id}");
    }

    readonly ManualTime _time = new(DateTimeOffset.UnixEpoch);
    readonly FakeEngine _engine = new();
    readonly FakeDesktop _desktop = new();
    readonly ScreenSwitchService _svc;
    public ScreenSwitchServiceTests() => _svc = new ScreenSwitchService(() => _engine, _desktop, _time) { SwitchTimeout = TimeSpan.Zero };

    static readonly SessionSet Mirror = new(SessionDisplay.Mirror), Extend = new(SessionDisplay.Extend);

    [Fact]
    public async Task Mirror_defaults_to_the_primary_screen_and_extend_puts_windows_back()
    {
        await _svc.TickAsync();
        var s = _svc.StateFor("A", allowed: true);
        Assert.Equal((SessionDisplay.Extend, null, true), (s.Display, s.Screen, s.CanSwitch));
        Assert.Equal([Primary, Second], s.Screens.Select(x => x.Id));   // sanal ekran listede yok, ana ekran önce

        await _svc.SetAsync("A", Mirror);
        Assert.Equal((SessionDisplay.Mirror, Primary), (_svc.StateFor("A", true).Display, _svc.StateFor("A", true).Screen));
        await _svc.SetAsync("A", Mirror);                               // aynı istek: pencereler yeniden taşınmaz
        await _svc.SetAsync("A", Extend);
        Assert.Equal([Primary, ""], _engine.Selections);
        Assert.Equal([$"move {Virtual}>{Primary}", $"restore 1>{Virtual}"], _desktop.Log);
        Assert.False(_svc.IsMirrored);
    }

    [Fact]
    public async Task Device_without_permission_sees_no_screens()
    {
        await _svc.TickAsync();
        var s = _svc.StateFor("A", allowed: false);
        Assert.False(s.CanSwitch);
        Assert.Empty(s.Screens);
    }

    [Fact]
    public async Task Second_stream_blocks_the_switch()
    {
        _engine.Streaming = ["A", "B"];
        await _svc.TickAsync();
        Assert.False(_svc.StateFor("A", true).CanSwitch);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("A", Mirror));
        Assert.Empty(_engine.Selections);
    }

    [Theory]
    [InlineData("yok")] [InlineData(Virtual)]
    public async Task Unknown_or_virtual_screen_is_rejected(string screen)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("A", Mirror with { Screen = screen }));
        Assert.Empty(_engine.Selections);
    }

    [Fact]
    public async Task Device_that_is_not_streaming_cannot_switch()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("C", Mirror));
        _engine.Old = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("A", Mirror));
        Assert.False(_svc.StateFor("A", true).CanSwitch);
    }

    [Fact]
    public async Task Screen_the_engine_cannot_open_leaves_everything_in_place()
    {
        _engine.Unusable = Second;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("A", Mirror with { Screen = Second }));
        Assert.False(_svc.IsMirrored);
        Assert.Empty(_desktop.Log);
        Assert.Equal(Virtual, _engine.Captured);

        await _svc.SetAsync("A", Mirror);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SetAsync("A", Mirror with { Screen = Second }));
        Assert.Equal(Primary, _engine.Selected);                        // önceki seçim sürer
    }

    [Fact]
    public async Task Lost_connection_is_held_then_returns_to_extend()
    {
        await _svc.SetAsync("A", Mirror);
        _engine.Streaming = [];
        await _svc.TickAsync();
        _time.Now += TimeSpan.FromMinutes(9);
        await _svc.TickAsync();
        Assert.Equal(Primary, _engine.Selected);
        _time.Now += TimeSpan.FromMinutes(1);
        await _svc.TickAsync();
        Assert.Equal("", _engine.Selected);
        Assert.Equal($"restore 1>{Virtual}", _desktop.Log[^1]);
        Assert.False(_svc.IsMirrored);
    }

    [Fact]
    public async Task Finished_session_forgets_the_choice()
    {
        await _svc.SetAsync("A", Mirror);
        (_engine.Session, _engine.Selected, _engine.Captured, _engine.Streaming) = ("", "", "", []);
        _desktop.Screens.RemoveAll(s => s.Id == Virtual);
        await _svc.TickAsync();
        Assert.False(_svc.IsMirrored);
        Assert.Single(_desktop.Log);                                    // sanal ekran yok: geri konacak yer de yok
    }

    [Fact]
    public async Task Disconnecting_on_the_pc_returns_to_extend_without_waiting()
    {
        await _svc.SetAsync("A", Mirror);
        await _svc.EndAsync("B");
        Assert.True(_svc.IsMirrored);
        _engine.Streaming = [];
        await _svc.EndAsync("A");
        Assert.False(_svc.IsMirrored);
        Assert.Equal("", _engine.Selected);
    }
}
