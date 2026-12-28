using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using MyG.MobileMonitor.Audio;
using MyG.MobileMonitor.Deck;
using MyG.MobileMonitor.Deck.Commands;
using MyG.MobileMonitor.Deck.Host;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Screens;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class LoopbackFeedTests
{
    readonly List<byte[]> _out = [];
    readonly LoopbackFeed _feed;
    public LoopbackFeedTests() => _feed = new(_out.Add);

    static byte[] Pcm(int chunks, byte value) => Enumerable.Repeat(value, chunks * LoopbackFeed.ChunkBytes).ToArray();

    [Fact]
    public void Sound_is_cut_into_10_ms_chunks()
    {
        var pcm = Pcm(2, 9);
        _feed.Write(pcm.AsSpan(0, 1000));
        Assert.Empty(_out);
        _feed.Write(pcm.AsSpan(1000));
        Assert.Equal([1920, 1920], _out.Select(c => c.Length));
    }

    [Fact]
    public void Silence_sends_nothing_and_ends_with_one_empty_chunk()
    {
        _feed.Write(Pcm(5, 0));
        _feed.Pause();
        Assert.Empty(_out);
        _feed.Write(Pcm(1, 9));
        _feed.Write(Pcm(100, 0));
        Assert.Equal(1 + LoopbackFeed.HangoverChunks + 1, _out.Count);
        Assert.Empty(_out[^1]);
        _feed.Pause();
        Assert.Equal(1 + LoopbackFeed.HangoverChunks + 1, _out.Count);
        _feed.Write(Pcm(1, 9));                        // ses yeniden başladı
        Assert.Equal(1920, _out[^1].Length);
    }

    [Fact]
    public void Short_gap_inside_music_is_kept()
    {
        _feed.Write(Pcm(1, 9));
        _feed.Write(Pcm(LoopbackFeed.HangoverChunks, 0));
        _feed.Write(Pcm(1, 9));
        Assert.DoesNotContain(_out, c => c.Length == 0);
    }
}

public sealed class DeckTabletAudioServiceTests : IDisposable
{
    const string Speaker = FakeAudioDevices.Speaker, Headset = FakeAudioDevices.Headset;

    sealed class FakeEngine : IDisplayEngine
    {
        public HashSet<string> Streaming = [];
        public Task<EngineDisplay?> GetDisplayAsync(CancellationToken ct = default) => Task.FromResult<EngineDisplay?>(new(Streaming.Count > 0 ? "V" : "", "", "", Streaming.Count));
        public Task SelectDisplayAsync(string name, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlySet<string>> GetStreamingDevicesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlySet<string>>(Streaming.ToHashSet());
    }

    sealed class FakeSession : IDeckAudioSession
    {
        public string? Closed;
        public Task CloseAsync(string reason) { Closed = reason; return Task.CompletedTask; }
    }

    readonly TempDir _dir = new();
    readonly ManualTime _time = new(DateTimeOffset.UnixEpoch);
    readonly FakeAudioDevices _dev = new() { Muted = { [Headset] = false } };
    readonly AudioSwitchService _svc;
    FakeEngine? _engine;   // null: motor kapalı
    bool _dedicated;

    public DeckTabletAudioServiceTests() => _svc = new(() => _engine, new SpeakerSilencer(_dev, _dir.File("audio.json")), () => _dedicated, _time);
    public void Dispose() => _dir.Dispose();

    async Task TickAsync(int seconds) { _time.Now += TimeSpan.FromSeconds(seconds); await _svc.TickAsync(); }

    async Task<FakeSession> ListenAsync(string device = "A")
    {
        await _svc.SelectAsync(device, "Tablet " + device);
        var s = new FakeSession();
        Assert.True(await _svc.AttachAsync(device, s));
        return s;
    }

    [Fact]
    public async Task Selecting_mutes_the_pc_without_the_engine_and_releasing_restores()
    {
        Assert.Equal(new DeckTabletOutput("Tablet", false), _svc.TabletRow());
        Assert.Equal(0, _dev.Tones);                   // listeyi göstermek ölçüm yapıp sesi kesmez
        var s = await ListenAsync();
        Assert.Equal(new DeckTabletOutput("Tablet", true, "A", "Tablet A"), _svc.TabletRow());
        Assert.True(_dev.Muted[Speaker]);
        await TickAsync(3600);
        Assert.True(_dev.Muted[Speaker]);
        await _svc.ReleaseAsync();
        Assert.False(_dev.Muted[Speaker]);
        Assert.NotNull(s.Closed);
        Assert.False(_svc.TabletRow()!.Selected);
    }

    [Fact]
    public async Task Only_the_selected_device_may_listen()
    {
        Assert.False(await _svc.AttachAsync("A", new FakeSession()));
        await _svc.SelectAsync("A", "A");
        Assert.False(await _svc.AttachAsync("B", new FakeSession()));
    }

    [Fact]
    public async Task Output_that_silences_the_loopback_is_labelled_and_works_as_both()
    {
        _dev.SilentLoopback.Add(Speaker);
        await ListenAsync();
        Assert.Equal(("Tablet + PC", true), (_svc.TabletRow()!.Name, _svc.TabletRow()!.Selected));
        Assert.False(_dev.Muted[Speaker]);
        await _svc.ReleaseAsync();
        Assert.Equal("Tablet + PC", _svc.TabletRow()!.Name);   // artık biliniyor
    }

    [Fact]
    public async Task Dedicated_device_never_mutes_the_speaker()
    {
        _dedicated = true;
        await ListenAsync();
        await TickAsync(3);
        Assert.True(_svc.TabletRow()!.Selected);
        Assert.Equal((false, 0), (_dev.Muted[Speaker], _dev.Tones));
    }

    [Fact]
    public async Task Second_tablet_takes_the_sound_from_the_first()
    {
        var a = await ListenAsync("A");
        var b = await ListenAsync("B");
        Assert.NotNull(a.Closed);
        await _svc.DetachAsync(a, ended: true);        // geç gelen kapanış ikincisini etkilemez
        Assert.Null(b.Closed);
        Assert.Equal(("B", true), (_svc.TabletRow()!.Device, _dev.Muted[Speaker]));
        Assert.False(await _svc.AttachAsync("A", new FakeSession()));
    }

    [Fact]
    public async Task Lost_tablet_gives_the_sound_back_after_30_seconds_and_takes_it_again()
    {
        var s = await ListenAsync();
        await _svc.DetachAsync(s, ended: false);
        await TickAsync(29);
        Assert.Equal((true, true), (_dev.Muted[Speaker], _svc.DeckActive));
        await TickAsync(1);
        Assert.Equal((false, false), (_dev.Muted[Speaker], _svc.TabletRow()!.Selected));
        Assert.True(await _svc.AttachAsync("A", new FakeSession()));
        Assert.Equal((true, true), (_dev.Muted[Speaker], _svc.DeckActive));
    }

    [Fact]
    public async Task Tablet_that_never_connects_or_stays_away_is_forgotten()
    {
        await _svc.SelectAsync("A", "A");
        await TickAsync(30);
        Assert.False(_dev.Muted[Speaker]);
        await TickAsync(600);
        Assert.False(_svc.NeedsTick);
        Assert.False(await _svc.AttachAsync("A", new FakeSession()));
    }

    [Fact]
    public async Task Tablet_giving_the_sound_back_restores_at_once()
    {
        var s = await ListenAsync();
        await _svc.DetachAsync(s, ended: true);
        Assert.Equal((false, false), (_dev.Muted[Speaker], _svc.NeedsTick));
    }

    [Fact]
    public async Task New_output_is_followed_and_user_unmuting_becomes_both()
    {
        await ListenAsync();
        _dev.Default = Headset;
        await TickAsync(3);
        Assert.Equal((false, true), (_dev.Muted[Speaker], _dev.Muted[Headset]));
        _dev.Muted[Headset] = false;
        await TickAsync(3);
        Assert.Equal(("Tablet + PC", true), (_svc.TabletRow()!.Name, _svc.TabletRow()!.Selected));
        await _svc.SelectAsync("A", "A");
        Assert.Equal(("Tablet", true), (_svc.TabletRow()!.Name, _dev.Muted[Headset]));
    }

    [Fact]
    public async Task Stream_of_the_same_tablet_takes_over_without_a_gap()
    {
        _engine = new();
        var s = await ListenAsync();
        await _svc.LeaveDeckAsync("A", toMonitor: true);
        Assert.NotNull(s.Closed);
        Assert.False(await _svc.AttachAsync("A", new FakeSession()));
        await TickAsync(5);
        Assert.True(_dev.Muted[Speaker]);
        _engine.Streaming = ["A"];
        await TickAsync(3);
        Assert.Equal((SessionAudio.Tablet, true, false), (_svc.Mode, _dev.Muted[Speaker], _svc.NeedsTick));
        Assert.Null(_svc.TabletRow());
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SelectAsync("B", "B"));
        (_engine.Streaming) = [];
        await TickAsync(3);
        Assert.False(_dev.Muted[Speaker]);
    }

    [Fact]
    public async Task Stream_that_never_starts_restores_after_30_seconds()
    {
        await ListenAsync();
        await _svc.LeaveDeckAsync("A", toMonitor: true);
        await TickAsync(30);
        Assert.Equal((SessionAudio.Both, false, false), (_svc.Mode, _dev.Muted[Speaker], _svc.NeedsTick));
    }

    [Fact]
    public async Task Stream_of_another_tablet_closes_the_deck_session_and_opens_the_speaker()
    {
        _engine = new();
        var s = await ListenAsync();
        _engine.Streaming = ["B"];
        await TickAsync(3);
        Assert.NotNull(s.Closed);
        Assert.Equal((SessionAudio.Both, false), (_svc.Mode, _dev.Muted[Speaker]));
    }

    [Fact]
    public async Task Stopping_the_engine_keeps_deck_audio_and_losing_permission_ends_it()
    {
        _engine = new();
        var s = await ListenAsync();
        await _svc.EndAsync("X");
        await _svc.ResetAsync();
        Assert.Equal((true, null), (_dev.Muted[Speaker], s.Closed));
        await _svc.LeaveDeckAsync("B", toMonitor: false);
        Assert.True(_dev.Muted[Speaker]);
        await _svc.LeaveDeckAsync("A", toMonitor: false);
        Assert.False(_dev.Muted[Speaker]);
        Assert.NotNull(s.Closed);
    }

    [Fact]
    public async Task Closing_the_program_restores()
    {
        await ListenAsync();
        _svc.Shutdown();
        Assert.False(_dev.Muted[Speaker]);
        await TickAsync(3);
        Assert.False(_dev.Muted[Speaker]);
    }

    [Fact]
    public async Task No_pc_output_looks_selected_while_the_tablet_plays()
    {
        var outputs = new DeckOutputs(_dev, _dir.File("o.json"), _svc);
        Assert.Contains(outputs.List(), o => o.Selected);
        await ListenAsync();
        Assert.DoesNotContain(outputs.List(), o => o.Selected);
        Assert.True(outputs.Tablet()!.Selected);
    }
}

/// <summary><c>/audio/v1</c>: gerçek TLS + WebSocket, sahte yakalama.</summary>
public sealed class DeckAudioPathTests : IAsyncLifetime
{
    sealed class FakeCapture : ILoopbackCapture
    {
        public int Running;
        public void Capture(Action<byte[]> emit, CancellationToken ct)
        {
            Interlocked.Increment(ref Running);
            while (!ct.WaitHandle.WaitOne(10)) emit(Enumerable.Repeat((byte)7, LoopbackFeed.ChunkBytes).ToArray());
            Interlocked.Decrement(ref Running);
        }
    }

    sealed class NoCommands : IDeckCommandExecutor
    {
        public void Execute(DeckCommand c) { }
        public IReadOnlyList<DeckShortcut> Shortcuts => [];
    }

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    readonly TempDir _dir = new();
    readonly FakeAudioDevices _dev = new();
    readonly FakeCapture _capture = new();
    readonly X509Certificate2 _server = NewCert("pc"), _deck = NewCert("deck"), _viewer = NewCert("viewer"), _monitor = NewCert("monitor");
    AudioSwitchService _audio = null!;
    DeckApiHost _host = null!;

    static X509Certificate2 NewCert(string cn)
    {
        using var key = RSA.Create(2048);
        using var c = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return X509CertificateLoader.LoadPkcs12(c.Export(X509ContentType.Pkcs12), null);
    }

    public ValueTask InitializeAsync()
    {
        var state = _dir.File("sunshine_state.json");
        File.WriteAllText(state, JsonSerializer.Serialize(new { root = new { named_devices = new[] {
            new { uuid = "D", cert = _deck.ExportCertificatePem() },
            new { uuid = "V", cert = _viewer.ExportCertificatePem() },
            new { uuid = "M", cert = _monitor.ExportCertificatePem() } } } }));
        var devices = new DeviceProfileStore(_dir.File("devices.json"));
        devices.Upsert(new DeviceProfile { DeviceId = "D", DisplayName = "Tablet", PreferredMode = DeviceMode.Deck, CanControlPc = true });
        devices.Upsert(new DeviceProfile { DeviceId = "V", DisplayName = "İzleyici", PreferredMode = DeviceMode.Deck });
        devices.Upsert(new DeviceProfile { DeviceId = "M", DisplayName = "Monitör", PreferredMode = DeviceMode.Monitor, CanControlPc = true });
        _audio = new(() => null, new SpeakerSilencer(_dev, _dir.File("audio.json")), () => false);
        _host = new DeckApiHost(new DeckHostOptions { BindAddress = IPAddress.Loopback, Port = 0 }, _server, new DeckDeviceAuthorizer(state, devices),
            new DeckProfileStore(_dir.File("profiles.json")), commands: new NoCommands(), audio: _audio, capture: _capture);
        _host.Start();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        foreach (var c in new[] { _server, _deck, _viewer, _monitor }) c.Dispose();
        _dir.Dispose();
    }

    async Task<ClientWebSocket> Connect(X509Certificate2 cert, string path = DeckHostOptions.AudioPath)
    {
        var ws = new ClientWebSocket();
        ws.Options.ClientCertificates = new X509CertificateCollection { cert };
        ws.Options.RemoteCertificateValidationCallback = (_, c, _, _) => c is not null && c.GetCertHashString() == _server.GetCertHashString();
        await ws.ConnectAsync(new Uri($"wss://127.0.0.1:{_host.Port}{path}"), Ct);
        return ws;
    }

    static async Task<(WebSocketMessageType Type, byte[] Data)> Recv(ClientWebSocket ws)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var buf = new byte[1 << 20];
        int n = 0;
        while (true)
        {
            var r = await ws.ReceiveAsync(buf.AsMemory(n), cts.Token);
            n += r.Count;
            if (r.EndOfMessage || r.MessageType == WebSocketMessageType.Close) return (r.MessageType, buf[..n]);
        }
    }

    static async Task<WebSocketCloseStatus?> CloseCode(ClientWebSocket ws)
    {
        while ((await Recv(ws)).Type != WebSocketMessageType.Close) { }
        return ws.CloseStatus;
    }

    static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) await Task.Delay(25, Ct);
        Assert.True(done());
    }

    [Fact]
    public async Task Selected_tablet_hears_pcm_and_does_not_count_as_a_client()
    {
        await _audio.SelectAsync("D", "Tablet");
        using var ws = await Connect(_deck);
        var (type, data) = await Recv(ws);
        Assert.Equal((WebSocketMessageType.Binary, LoopbackFeed.ChunkBytes, 7), (type, data.Length, data[0]));
        Assert.Equal((false, 0), (_host.HasClients, _host.ConnectionCount));
        Assert.True(_dev.Muted[FakeAudioDevices.Speaker]);

        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "PC'ye ver", Ct);   // bildirimdeki düğme
        await Until(() => !_audio.NeedsTick && _capture.Running == 0);
        Assert.False(_dev.Muted[FakeAudioDevices.Speaker]);
    }

    [Fact]
    public async Task Devices_without_permission_deck_mode_or_selection_are_refused()
    {
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(_viewer));
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(_monitor));
        using var ws = await Connect(_deck);           // izinli ama "Tablet" seçilmedi
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, await CloseCode(ws));
        Assert.Equal(0, _capture.Running);
    }

    [Fact]
    public async Task Broken_connection_keeps_the_selection_and_the_tablet_returns()
    {
        await _audio.SelectAsync("D", "Tablet");
        using (var ws = await Connect(_deck))
        {
            await Recv(ws);
            ws.Abort();
        }
        await Until(() => _capture.Running == 0);
        Assert.True(_audio.DeckActive);
        Assert.True(_dev.Muted[FakeAudioDevices.Speaker]);
        using var again = await Connect(_deck);
        Assert.Equal(WebSocketMessageType.Binary, (await Recv(again)).Type);
    }

    [Fact]
    public async Task Choosing_a_pc_output_tells_the_tablet_not_to_return()
    {
        await _audio.SelectAsync("D", "Tablet");
        using var ws = await Connect(_deck);
        await Recv(ws);
        var release = _audio.ReleaseAsync();
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, await CloseCode(ws));
        await release;
        await Until(() => _capture.Running == 0);
    }

    [Fact]
    public async Task Tablet_command_selects_the_device_that_sent_it()
    {
        using var ws = await Connect(_deck, DeckHostOptions.Path);
        async Task<JsonElement> Ask(string type, object payload)
        {
            await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { version = 1, messageId = Guid.NewGuid().ToString(), type, timestampUtc = DateTimeOffset.UtcNow, payload }, DeckCodec.Json), WebSocketMessageType.Text, true, Ct);
            return JsonDocument.Parse((await Recv(ws)).Data).RootElement;
        }
        var ready = (await Ask("session.hello", new { protocolVersion = 1, appVersion = "test", screenClass = "tablet" })).GetProperty("payload");
        Assert.True(ready.GetProperty("tabletAudio").GetBoolean());
        var widget = DeckTemplates.Default().Pages.SelectMany(p => p.Widgets).First(w => w.Type == DeckWidgetTypes.Outputs).Id;
        Assert.Equal("widget.command.result", (await Ask("widget.command", new { widgetId = widget, command = "tablet" })).GetProperty("type").GetString());
        Assert.Equal("D", _audio.TabletRow()!.Device);
        await Ask("widget.command", new { widgetId = widget, command = "select:{0.0.0.00000000}.{3f2a1b4c-0000-4d5e-8f90-aabbccddeeff}" });
        Assert.False(_audio.TabletRow()!.Selected);
    }
}
