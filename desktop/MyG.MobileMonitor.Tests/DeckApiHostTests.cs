using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using MyG.MobileMonitor.Deck;
using MyG.MobileMonitor.Deck.Host;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Deck.Telemetry;
using MyG.MobileMonitor.Devices;
using Xunit;

namespace MyG.MobileMonitor.Tests;

/// <summary>Gerçek TLS + WebSocket üzerinden loopback entegrasyon testi (sahte sertifikalar, gerçek protokol).</summary>
public sealed class DeckApiHostTests : IAsyncLifetime
{
    readonly TempDir _dir = new();
    readonly X509Certificate2 _server = NewCert("pc");
    readonly X509Certificate2 _deck = NewCert("deck"), _viewer = NewCert("viewer"), _monitor = NewCert("monitor"), _stranger = NewCert("x");
    DeviceProfileStore _devices = null!;
    DeckProfileStore _profiles = null!;
    DeckApiHost _host = null!;
    readonly TelemetryCollector _telemetry = new([new CpuStub()], interval: Timeout.InfiniteTimeSpan);

    sealed class CpuStub : ITelemetrySource
    {
        public double Value = 12.5;
        public IReadOnlyList<string> Metrics { get; } = [TelemetryMetrics.CpuUsage];
        public IEnumerable<MetricSample> Sample() => [MetricSample.Ok(TelemetryMetrics.CpuUsage, Value)];
        public void Reset() { }
    }
    readonly CommandStub _commands = new();
    Func<string, DeviceMode, Task> _changeMode = (_, _) => Task.CompletedTask;

    sealed class ClipStub : MyG.MobileMonitor.Deck.Commands.IClipboardHistory
    {
        public List<MyG.MobileMonitor.Deck.Commands.ClipItem> List = [new(7, "merhaba"), new(3, new string('x', 5000))];
        public IReadOnlyList<MyG.MobileMonitor.Deck.Commands.ClipItem> Items => List;
        public event Action? Changed;
        public void Raise() => Changed?.Invoke();
        public void EnsureStarted() { }
        public void Paste(long id) { }
    }

    sealed class CommandStub : MyG.MobileMonitor.Deck.Commands.IDeckCommandExecutor
    {
        public readonly List<MyG.MobileMonitor.Deck.Commands.DeckCommand> Ran = new();
        public string? Fail;
        public readonly ClipStub Clip = new();
        public MyG.MobileMonitor.Deck.Commands.IClipboardHistory? Clipboard => Clip;
        public void Execute(MyG.MobileMonitor.Deck.Commands.DeckCommand c) { if (Fail is { } f) throw new InvalidOperationException(f); Ran.Add(c); }
        public IReadOnlyList<DeckShortcut> Shortcuts { get; } = [new() { Id = "s1", Title = "Proje", Kind = DeckShortcutKind.Folder, Target = @"C:\gizli\yol", Icon = "aWNvbg==" }];
    }
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static X509Certificate2 NewCert(string cn)
    {
        using var key = RSA.Create(2048);
        using var c = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return X509CertificateLoader.LoadPkcs12(c.Export(X509ContentType.Pkcs12), null);
    }

    public ValueTask InitializeAsync()
    {
        var state = _dir.File("sunshine_state.json");
        File.WriteAllText(state, JsonSerializer.Serialize(new { root = new { named_devices = new[] {
            new { uuid = "D", cert = _deck.ExportCertificatePem() },
            new { uuid = "V", cert = _viewer.ExportCertificatePem() },
            new { uuid = "M", cert = _monitor.ExportCertificatePem() } } } }));
        _devices = new DeviceProfileStore(_dir.File("devices.json"));
        _devices.Upsert(new DeviceProfile { DeviceId = "D", DisplayName = "Telefon", PreferredMode = DeviceMode.Deck, CanEditDeck = true, CanControlPc = true });
        _devices.Upsert(new DeviceProfile { DeviceId = "V", DisplayName = "İzleyici", PreferredMode = DeviceMode.Deck });
        _devices.Upsert(new DeviceProfile { DeviceId = "M", DisplayName = "Tablet", PreferredMode = DeviceMode.Monitor });
        _profiles = new DeckProfileStore(_dir.File("deck-profiles.json"));
        _host = new DeckApiHost(new DeckHostOptions { BindAddress = IPAddress.Loopback, Port = 0 }, _server, new DeckDeviceAuthorizer(state, _devices), _profiles, telemetry: _telemetry, commands: _commands, changeMode: (id, m) => _changeMode(id, m));
        _host.Start();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _telemetry.Dispose();
        foreach (var c in new[] { _server, _deck, _viewer, _monitor, _stranger }) c.Dispose();
        _dir.Dispose();
    }

    async Task<ClientWebSocket> Connect(X509Certificate2 clientCert, string path = DeckHostOptions.Path)
    {
        var ws = new ClientWebSocket();
        ws.Options.ClientCertificates = new X509CertificateCollection { clientCert };
        // Android'deki gibi: PC sertifikası parmak iziyle pinlenir
        ws.Options.RemoteCertificateValidationCallback = (_, cert, _, _) => cert is not null && cert.GetCertHashString() == _server.GetCertHashString();
        await ws.ConnectAsync(new Uri($"wss://127.0.0.1:{_host.Port}{path}"), Ct);
        return ws;
    }

    static async Task<string> Send(ClientWebSocket ws, string type, object payload)
    {
        var id = Guid.NewGuid().ToString();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, messageId = id, type, timestampUtc = DateTimeOffset.UtcNow, payload }, DeckCodec.Json);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, Ct);
        return id;
    }

    static async Task<JsonElement> Recv(ClientWebSocket ws)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var buf = new byte[1 << 20];
        int n = 0;
        while (true)
        {
            var r = await ws.ReceiveAsync(buf.AsMemory(n), cts.Token);
            if (r.MessageType == WebSocketMessageType.Close) throw new WebSocketException("kapandı: " + ws.CloseStatusDescription);
            n += r.Count;
            if (r.EndOfMessage) return JsonDocument.Parse(buf.AsMemory(0, n)).RootElement.Clone();
        }
    }

    static Task<string> Hello(ClientWebSocket ws) => Send(ws, "session.hello", new { protocolVersion = 1, appVersion = "test", screenClass = "phonePortrait" });

    static object Content(string name) => new DeckProfileContent { Name = name, Pages = [new DeckPage { Id = "main", Title = "Ana", Widgets = [new DeckWidget { Id = "c", Type = "cpu" }] }] };

    [Fact]
    public async Task Deck_device_opens_session_reads_and_updates_profile()
    {
        using var ws = await Connect(_deck);
        var helloId = await Hello(ws);
        var ready = await Recv(ws);
        Assert.Equal("session.ready", ready.GetProperty("type").GetString());
        Assert.Equal(helloId, ready.GetProperty("replyTo").GetString());
        Assert.Equal("D", ready.GetProperty("payload").GetProperty("deviceId").GetString());
        Assert.True(ready.GetProperty("payload").GetProperty("canEditDeck").GetBoolean());

        var pingId = await Send(ws, "ping", new { });
        var pong = await Recv(ws);
        Assert.Equal(("pong", pingId), (pong.GetProperty("type").GetString(), pong.GetProperty("replyTo").GetString()));

        await Send(ws, "profile.get", new { profileId = (string?)null });
        Assert.Equal(1, (await Recv(ws)).GetProperty("payload").GetProperty("profile").GetProperty("revision").GetInt64());

        var updId = await Send(ws, "profile.update", new { profileId = "default", baseRevision = 1, content = Content("Masaüstü") });
        var msgs = new[] { await Recv(ws), await Recv(ws) };   // yanıt + profile.changed (sıra garantisi yok)
        var snap = msgs.Single(m => m.GetProperty("type").GetString() == "profile.snapshot");
        Assert.Equal(updId, snap.GetProperty("replyTo").GetString());
        Assert.Equal(2, snap.GetProperty("payload").GetProperty("profile").GetProperty("revision").GetInt64());
        Assert.Contains(msgs, m => m.GetProperty("type").GetString() == "profile.changed");
        Assert.Equal("Masaüstü", _profiles.Get("default")!.Content.Name);

        await Send(ws, "profile.update", new { profileId = "default", baseRevision = 1, content = Content("Eski") });
        var conflict = await Recv(ws);
        Assert.Equal("conflict", conflict.GetProperty("payload").GetProperty("code").GetString());
        Assert.Equal(2, conflict.GetProperty("payload").GetProperty("current").GetProperty("revision").GetInt64());
    }

    [Fact]
    public async Task Viewer_without_edit_permission_is_forbidden_and_receives_pushes()
    {
        using var viewer = await Connect(_viewer);
        await Hello(viewer);
        await Recv(viewer);
        await Send(viewer, "profile.update", new { profileId = "default", baseRevision = 1, content = Content("X") });
        Assert.Equal("forbidden", (await Recv(viewer)).GetProperty("payload").GetProperty("code").GetString());

        _profiles.Update("default", 1, (DeckProfileContent)Content("PC'den"));       // PC'de düzenlendi
        var push = await Recv(viewer);
        Assert.Equal("profile.changed", push.GetProperty("type").GetString());
        Assert.Equal("PC'den", push.GetProperty("payload").GetProperty("profile").GetProperty("content").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Monitor_mode_and_unpaired_certificates_are_rejected_before_websocket()
    {
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(_monitor));
        await Assert.ThrowsAnyAsync<Exception>(() => Connect(_stranger));
        Assert.Equal(0, _host.ConnectionCount);
    }

    [Fact]
    public async Task Messages_before_hello_close_the_session()
    {
        using var ws = await Connect(_deck);
        await Send(ws, "ping", new { });
        Assert.Equal("forbidden", (await Recv(ws)).GetProperty("payload").GetProperty("code").GetString());
        await Assert.ThrowsAsync<WebSocketException>(() => Recv(ws));
    }

    [Fact]
    public async Task Closing_a_device_ends_its_session()
    {
        using var ws = await Connect(_deck);
        await Hello(ws);
        await Recv(ws);
        Assert.Equal(["D"], _host.ConnectedDevices);
        await _host.CloseDeviceAsync("D", "Mod değişti");
        await Assert.ThrowsAnyAsync<Exception>(() => Recv(ws));
    }

    [Fact]
    public async Task Telemetry_subscription_sends_snapshot_then_only_changes()
    {
        using var ws = await Connect(_viewer);
        await Hello(ws);
        await Recv(ws);
        await Send(ws, "telemetry.subscribe", new { metrics = new[] { "disk.smart" } });
        Assert.Equal("bad_request", (await Recv(ws)).GetProperty("payload").GetProperty("code").GetString());

        await Send(ws, "telemetry.subscribe", new { metrics = new[] { "cpu.usage", "cpu.temperature" } });
        var snap = (await Recv(ws)).GetProperty("payload").GetProperty("metrics");
        Assert.Equal(("pending", "%"), (snap[0].GetProperty("status").GetString(), snap[0].GetProperty("unit").GetString()));
        Assert.Equal("unavailable", snap[1].GetProperty("status").GetString());   // bu PC'de kaynak yok: sahte değer yok
        Assert.True(_telemetry.IsRunning);

        _telemetry.SampleNow();
        var delta = await Recv(ws);
        Assert.Equal("telemetry.delta", delta.GetProperty("type").GetString());
        var v = delta.GetProperty("payload").GetProperty("values").EnumerateArray().Single();
        Assert.Equal(("cpu.usage", 12.5), (v.GetProperty("id").GetString(), v.GetProperty("value").GetDouble()));

        _telemetry.SampleNow();                       // değişmedi → delta yok
        var pingId = await Send(ws, "ping", new { });
        Assert.Equal(pingId, (await Recv(ws)).GetProperty("replyTo").GetString());

        await Send(ws, "telemetry.subscribe", new { metrics = Array.Empty<string>() });
        await Recv(ws);
        Assert.False(_telemetry.IsRunning);           // abone kalmadı → toplama durdu
    }

    [Fact]
    public async Task Command_runs_only_the_action_stored_on_the_pc()
    {
        using var ws = await Connect(_deck);
        await Hello(ws);
        var ready = await Recv(ws);
        Assert.True(ready.GetProperty("payload").GetProperty("canControlPc").GetBoolean());
        string Id(string type, string? action = null) => _profiles.Get("default")!.Content.Pages.SelectMany(p => p.Widgets).First(w => w.Type == type && (action is null || w.Action == action)).Id;
        async Task<(string Type, string? Code)> Cmd(object payload)
        {
            var id = await Send(ws, "widget.command", payload);
            var r = await Recv(ws);
            Assert.Equal(id, r.GetProperty("replyTo").GetString());
            return (r.GetProperty("type").GetString()!, r.GetProperty("payload").TryGetProperty("code", out var c) ? c.GetString() : null);
        }

        Assert.Equal(("widget.command.result", null), await Cmd(new { widgetId = Id("action", "win.desktop"), command = "run" }));
        Assert.Equal(("widget.command.result", null), await Cmd(new { widgetId = Id("volume"), command = "set", value = 140 }));
        Assert.Equal(new("win.desktop"), _commands.Ran[0]);
        Assert.Equal(new("volume.set", 100), _commands.Ran[1]);                       // düzey 0-100'e sıkıştırılır

        Assert.Equal(("error", "invalid"), await Cmd(new { widgetId = Id("cpu"), command = "run" }));
        Assert.Equal(("error", "invalid"), await Cmd(new { widgetId = Id("media"), command = "power.shutdown" }));   // eylem istemciden seçilemez
        Assert.Equal(("error", "not_found"), await Cmd(new { widgetId = "yok", command = "run" }));
        Assert.Equal(("error", "confirm_required"), await Cmd(new { widgetId = Id("action", "power.shutdown"), command = "run" }));
        Assert.Equal(2, _commands.Ran.Count);
        Assert.Equal(("widget.command.result", null), await Cmd(new { widgetId = Id("action", "power.shutdown"), command = "run", confirmed = true }));

        _commands.Fail = "olmadı";
        Assert.Equal(("error", "command_failed"), await Cmd(new { widgetId = Id("mic"), command = "toggle" }));
    }

    [Fact]
    public async Task Device_without_control_permission_cannot_run_commands_but_stays_connected()
    {
        using var ws = await Connect(_viewer);
        await Hello(ws);
        Assert.False((await Recv(ws)).GetProperty("payload").GetProperty("canControlPc").GetBoolean());
        var id = _profiles.Get("default")!.Content.Pages[0].Widgets.First(w => w.Type == "action").Id;
        for (int i = 0; i < 12; i++)
        {
            await Send(ws, "widget.command", new { widgetId = id, command = "run" });
            Assert.Equal("forbidden", (await Recv(ws)).GetProperty("payload").GetProperty("code").GetString());
        }
        Assert.Empty(_commands.Ran);
    }

    [Fact]
    public async Task Clipboard_is_only_visible_to_devices_with_control_permission()
    {
        using var ws = await Connect(_deck);
        await Hello(ws);
        await Recv(ws);
        await Send(ws, "clipboard.subscribe", new { active = true });
        var items = (await Recv(ws)).GetProperty("payload").GetProperty("items");
        Assert.Equal(("merhaba", false), (items[0].GetProperty("text").GetString(), items[0].GetProperty("truncated").GetBoolean()));
        Assert.Equal((4000, true), (items[1].GetProperty("text").GetString()!.Length, items[1].GetProperty("truncated").GetBoolean()));
        _commands.Clip.List.Insert(0, new(8, "yeni"));
        _commands.Clip.Raise();
        Assert.Equal("yeni", (await Recv(ws)).GetProperty("payload").GetProperty("items")[0].GetProperty("text").GetString());
        var w = _profiles.Get("default")!.Content.Pages.SelectMany(p => p.Widgets).First(x => x.Type == "clipboard").Id;
        await Send(ws, "widget.command", new { widgetId = w, command = "paste", value = 807 });
        Assert.Equal("widget.command.result", (await Recv(ws)).GetProperty("type").GetString());
        Assert.Equal(new("clipboard.paste", 807), _commands.Ran.Single());      // kimlik 100'e sıkıştırılmaz

        using var viewer = await Connect(_viewer);
        await Hello(viewer);
        await Recv(viewer);
        await Send(viewer, "clipboard.subscribe", new { active = true });
        Assert.Equal(0, (await Recv(viewer)).GetProperty("payload").GetProperty("items").GetArrayLength());
        _commands.Clip.Raise();
        var ping = await Send(viewer, "ping", new { });
        Assert.Equal(ping, (await Recv(viewer)).GetProperty("replyTo").GetString());   // değişiklik de gelmedi
    }

    [Fact]
    public async Task Foreground_program_focuses_its_page_and_releases_it()
    {
        using var ws = await Connect(_deck);
        await Hello(ws);
        await Recv(ws);
        async Task<string?> Focus()
        {
            var m = await Recv(ws);
            Assert.Equal("page.focus", m.GetProperty("type").GetString());
            return m.GetProperty("payload").GetProperty("pageId").GetString();
        }
        _host.SetForegroundApp("Chrome");                   // büyük/küçük harf fark etmez
        Assert.Equal("app-web", await Focus());
        _host.SetForegroundApp("msedge");                   // aynı sayfa: yeniden bildirilmez
        _host.SetForegroundApp("devenv");
        Assert.Equal("app-vs", await Focus());
        _host.SetForegroundApp("notepad");
        Assert.Null(await Focus());

        _host.SetForegroundApp("EXCEL");
        await Focus();
        using var late = await Connect(_viewer);            // sonradan bağlanan, profilden sonra öğrenir
        await Hello(late);
        await Recv(late);
        await Send(late, "profile.get", new { profileId = (string?)null });
        Assert.Equal("profile.snapshot", (await Recv(late)).GetProperty("type").GetString());
        Assert.Equal("app-xl", (await Recv(late)).GetProperty("payload").GetProperty("pageId").GetString());
    }

    static (string? Type, string? Mode) ModeOf(JsonElement e) => (e.GetProperty("type").GetString(), e.GetProperty("payload").GetProperty("mode").GetString());

    [Fact]
    public async Task Monitor_device_can_switch_itself_to_deck_over_the_mode_link()
    {
        _changeMode = async (id, m) =>
        {
            await _host.NotifyModeChangingAsync(id, m);
            var p = _devices.Get(id)!;
            p.PreferredMode = m;
            _devices.Upsert(p);
            await _host.NotifyModeAsync(id, m);
        };
        using var ws = await Connect(_monitor, DeckHostOptions.ModePath);
        await Hello(ws);
        Assert.Equal(("mode.state", "monitor"), ModeOf(await Recv(ws)));
        Assert.Equal("test", _host.AppVersionOf("M"));
        Assert.Null(_host.AppVersionOf("D"));

        var id = await Send(ws, "mode.set", new { mode = "deck" });
        Assert.Equal(("mode.changing", "deck"), ModeOf(await Recv(ws)));
        Assert.Equal(("mode.state", "deck"), ModeOf(await Recv(ws)));
        var reply = await Recv(ws);
        Assert.Equal(("mode.state", "deck"), ModeOf(reply));
        Assert.Equal(id, reply.GetProperty("replyTo").GetString());
        using var panel = await Connect(_monitor);          // artık Deck paneli de açılır
    }

    [Fact]
    public async Task Pc_side_mode_change_is_pushed_and_link_survives_panel_close()
    {
        using var ws = await Connect(_deck, DeckHostOptions.ModePath);
        await Hello(ws);
        await Recv(ws);
        Assert.Empty(_host.ConnectedDevices);               // mod oturumu "Deck olarak bağlı" sayılmaz
        await _host.ClosePanelsAsync("D", "Mod değişti");
        await _host.NotifyModeAsync("D", DeviceMode.Monitor);
        Assert.Equal(("mode.state", "monitor"), ModeOf(await Recv(ws)));
        await _host.CloseDeviceAsync("D", "Eşleşme kaldırıldı");
        await Assert.ThrowsAnyAsync<Exception>(() => Recv(ws));
    }

    [Fact]
    public async Task Mode_link_only_changes_mode()
    {
        _changeMode = (_, _) => throw new InvalidOperationException("Paylaşım kapalı");
        using var ws = await Connect(_monitor, DeckHostOptions.ModePath);
        await Hello(ws);
        await Recv(ws);
        async Task<string?> Code(string type, object payload)
        {
            await Send(ws, type, payload);
            return (await Recv(ws)).GetProperty("payload").GetProperty("code").GetString();
        }
        Assert.Equal("command_failed", await Code("mode.set", new { mode = "deck" }));
        Assert.Equal("invalid", await Code("mode.set", new { mode = "none" }));     // tablet kendini listeden çıkaramaz
        Assert.Equal("unknown_type", await Code("profile.get", new { profileId = (string?)null }));
        Assert.Equal("unknown_type", await Code("widget.command", new { widgetId = "w1", command = "run" }));
        await Assert.ThrowsAnyAsync<Exception>(() => Connect(_stranger, DeckHostOptions.ModePath));
    }

    sealed class SessionStub : MyG.MobileMonitor.Screens.ISessionControl
    {
        public event Action? StateChanged;
        public readonly List<(string Id, SessionSet Request)> Got = new();
        public SessionDisplay Display;
        public string? Fail;
        public SessionState StateFor(string deviceId, bool allowed) => new(Display, Display == SessionDisplay.Mirror ? "M1" : null, [new("M1", "Ekran 1", true)], allowed);
        public Task SetAsync(string deviceId, SessionSet request)
        {
            if (Fail is { } f) throw new InvalidOperationException(f);
            Got.Add((deviceId, request));
            Display = request.Display ?? Display;
            return Task.CompletedTask;
        }
        public void Raise() => StateChanged?.Invoke();
    }

    [Fact]
    public async Task Session_state_is_pushed_and_only_permitted_devices_can_change_it()
    {
        await _host.DisposeAsync();
        var session = new SessionStub();
        _host = new DeckApiHost(new DeckHostOptions { BindAddress = IPAddress.Loopback, Port = 0 }, _server,
            new DeckDeviceAuthorizer(_dir.File("sunshine_state.json"), _devices), _profiles, session: session);
        _host.Start();
        static (string? Type, string? Display, bool Can) StateOf(JsonElement e) => (e.GetProperty("type").GetString(),
            e.GetProperty("payload").GetProperty("display").GetString(), e.GetProperty("payload").GetProperty("canSwitch").GetBoolean());

        using var ws = await Connect(_monitor, DeckHostOptions.ModePath);
        await Hello(ws);
        Assert.Equal("mode.state", (await Recv(ws)).GetProperty("type").GetString());
        Assert.Equal(("session.state", "extend", true), StateOf(await Recv(ws)));

        var id = await Send(ws, "session.set", new { display = "mirror" });
        var reply = await Recv(ws);
        Assert.Equal(("session.state", "mirror", true), StateOf(reply));
        Assert.Equal(id, reply.GetProperty("replyTo").GetString());
        Assert.Equal([("M", new SessionSet(SessionDisplay.Mirror))], session.Got);

        session.Raise();                                        // durum aynı: yeniden gönderilmez
        await PingPong(ws);
        session.Display = SessionDisplay.Extend;                // PC'den değiştirildi
        session.Raise();
        Assert.Equal(("session.state", "extend", true), StateOf(await Recv(ws)));

        async Task<string?> Code(ClientWebSocket s, object payload)
        {
            await Send(s, "session.set", payload);
            return (await Recv(s)).GetProperty("payload").GetProperty("code").GetString();
        }
        Assert.Equal("invalid", await Code(ws, new { display = "extend", screen = "M1" }));
        session.Fail = "ikinci tablet";
        Assert.Equal("command_failed", await Code(ws, new { display = "mirror" }));
        session.Fail = null;

        var p = _devices.Get("M")!;
        p.CanControlPc = false;                                 // izin oturum açıkken kapatıldı
        _devices.Upsert(p);
        Assert.Equal("forbidden", await Code(ws, new { display = "mirror" }));

        using var viewer = await Connect(_viewer, DeckHostOptions.ModePath);   // Deck modunda, izin verilmemiş
        await Hello(viewer);
        await Recv(viewer);
        Assert.Equal(("session.state", "extend", false), StateOf(await Recv(viewer)));
        Assert.Equal("forbidden", await Code(viewer, new { display = "mirror" }));
        Assert.Single(session.Got);

        using var charge = await OpenCharge(_monitor, enabled: false);
        Assert.Equal("unknown_type", await Code(charge, new { display = "mirror" }));
    }

    static object Charge(int ma = 1500, int level = 80) => new { ma, mv = 4000, level, plugged = true, status = "charging", model = "SM-T500" };

    [Fact]
    public async Task Charge_reports_follow_the_setting_and_carry_the_certificate_identity()
    {
        var got = new System.Collections.Concurrent.ConcurrentQueue<(string Id, int Ma)>();
        var lost = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.ChargeReported += (id, r) => got.Enqueue((id, r.Ma));
        _host.ChargeLost += id => lost.TrySetResult(id);
        using var ws = await Connect(_monitor, DeckHostOptions.ModePath);
        await Hello(ws);
        Assert.Equal("mode.state", (await Recv(ws)).GetProperty("type").GetString());

        async Task Ping()
        {
            var id = await Send(ws, "ping", new { });
            var pong = await Recv(ws);
            Assert.Equal(("pong", id), (pong.GetProperty("type").GetString(), pong.GetProperty("replyTo").GetString()));   // arada abonelik ya da hata yok
        }
        async Task Subscribed(bool enabled)
        {
            var m = await Recv(ws);
            Assert.Equal("charge.subscribe", m.GetProperty("type").GetString());
            Assert.Equal(enabled, m.GetProperty("payload").GetProperty("enabled").GetBoolean());
        }

        await Send(ws, "charge.report", Charge());             // ayar kapalı: abonelik gelmedi, rapor atlanır
        await Ping();
        Assert.Empty(got);

        await _host.SetChargeReportsAsync(true);
        await Subscribed(true);
        await Send(ws, "charge.report", Charge(level: 101));   // geçersizler hatasız atlanır, bağlantı sürer
        await Send(ws, "charge.report", new { ma = 1 });
        await Send(ws, "charge.report", Charge(1234));
        await Ping();
        Assert.Equal([("M", 1234)], got.ToArray());

        using var late = await Connect(_deck, DeckHostOptions.ModePath);   // ayar açıkken bağlanan hemen abone edilir
        await Hello(late);
        await Recv(late);
        Assert.Equal("charge.subscribe", (await Recv(late)).GetProperty("type").GetString());

        await _host.SetChargeReportsAsync(false);
        await Subscribed(false);
        await Send(ws, "charge.report", Charge());
        await Ping();
        Assert.Single(got);

        await _host.CloseDeviceAsync("M", "Kapandı");
        Assert.Equal("M", await lost.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    [Fact]
    public async Task Charge_report_is_not_accepted_on_the_deck_session()
    {
        await _host.SetChargeReportsAsync(true);
        using var ws = await Connect(_deck);
        await Hello(ws);
        await Recv(ws);
        await Send(ws, "charge.report", Charge());
        Assert.Equal("unknown_type", (await Recv(ws)).GetProperty("payload").GetProperty("code").GetString());
    }

    async Task<ClientWebSocket> OpenCharge(X509Certificate2 cert, bool enabled)
    {
        var ws = await Connect(cert, DeckHostOptions.ChargePath);
        var id = await Hello(ws);
        var m = await Recv(ws);
        Assert.Equal(("charge.subscribe", id), (m.GetProperty("type").GetString(), m.GetProperty("replyTo").GetString()));
        Assert.Equal(enabled, m.GetProperty("payload").GetProperty("enabled").GetBoolean());
        return ws;
    }

    static async Task PingPong(ClientWebSocket ws)
    {
        var id = await Send(ws, "ping", new { });
        Assert.Equal(id, (await Recv(ws)).GetProperty("replyTo").GetString());
    }

    [Fact]
    public async Task Charge_session_does_not_count_as_a_device_in_use()
    {
        int changed = 0;
        _host.ConnectionsChanged += () => changed++;
        var got = new System.Collections.Concurrent.ConcurrentQueue<(string Id, int Ma)>();
        _host.ChargeReported += (id, r) => got.Enqueue((id, r.Ma));
        await _host.SetChargeReportsAsync(true);
        using var ws = await OpenCharge(_monitor, enabled: true);
        await Send(ws, "charge.report", Charge(1234));
        await PingPong(ws);

        Assert.Equal([("M", 1234)], got.ToArray());
        Assert.False(_host.HasClients);
        Assert.Equal(0, _host.ConnectionCount);
        Assert.Empty(_host.ConnectedDevices);
        Assert.Null(_host.AppVersionOf("M"));
        Assert.Equal(0, changed);
    }

    [Fact]
    public async Task Charge_session_rejects_unpaired_devices_and_everything_but_charge()
    {
        var ex = await Assert.ThrowsAsync<WebSocketException>(() => Connect(_stranger, DeckHostOptions.ChargePath));
        Assert.Contains("403", ex.Message);

        _changeMode = (_, _) => throw new InvalidOperationException("çağrılmamalı");
        using var ws = await OpenCharge(_deck, enabled: false);
        foreach (var (type, payload) in new (string, object)[]
        {
            ("mode.set", new { mode = "monitor" }), ("profile.get", new { profileId = (string?)null }), ("profile.list", new { }),
            ("telemetry.subscribe", new { metrics = new[] { "cpu.usage" } }), ("widget.command", new { widgetId = "w1", command = "run" }),
            ("clipboard.subscribe", new { active = true }), ("shortcut.list", new { }),
        })
        {
            await Send(ws, type, payload);
            Assert.Equal("unknown_type", (await Recv(ws)).GetProperty("payload").GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Charge_session_follows_the_setting_and_unpairing()
    {
        int got = 0;
        _host.ChargeReported += (_, _) => Interlocked.Increment(ref got);
        using var ws = await OpenCharge(_monitor, enabled: false);
        await Send(ws, "charge.report", Charge());
        await PingPong(ws);
        Assert.Equal(0, got);
        foreach (var on in new[] { true, false })
        {
            await _host.SetChargeReportsAsync(on);
            Assert.Equal(on, (await Recv(ws)).GetProperty("payload").GetProperty("enabled").GetBoolean());
        }
        await _host.CloseSessionsAsync("M", "Kullanılmıyor");
        await PingPong(ws);                                   // kullanım bitti ama eşleşme sürüyor
        await _host.CloseDeviceAsync("M", "Eşleşme kaldırıldı");
        await Assert.ThrowsAnyAsync<Exception>(() => Recv(ws));
    }

    [Fact]
    public async Task Row_is_lost_only_when_both_sessions_are_closed()
    {
        var lost = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var background = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        _host.ChargeLost += lost.Enqueue;
        _host.ChargeBackgroundChanged += (_, on) => background.Enqueue(on);
        static async Task Until(Func<bool> done)
        {
            for (int i = 0; i < 200 && !done(); i++) await Task.Delay(50, Ct);
            Assert.True(done());
        }
        await _host.SetChargeReportsAsync(true);
        using var mode = await Connect(_monitor, DeckHostOptions.ModePath);
        await Hello(mode);
        Assert.Equal("mode.state", (await Recv(mode)).GetProperty("type").GetString());
        var sub = (await Recv(mode)).GetProperty("payload");
        Assert.True(sub.GetProperty("enabled").GetBoolean());
        Assert.True(sub.GetProperty("background").GetBoolean());

        using var first = await OpenCharge(_monitor, enabled: true);
        using var second = await OpenCharge(_monitor, enabled: true);          // yenisi eskisinin yerine geçer
        await Assert.ThrowsAnyAsync<Exception>(() => Recv(first));
        await PingPong(second);

        await _host.CloseSessionsAsync("M", "Kapandı");
        await Until(() => !_host.HasClients);
        await PingPong(second);
        Assert.Empty(lost);
        Assert.Equal([true], background.ToArray());

        await _host.CloseDeviceAsync("M", "Kapandı");
        await Until(() => !lost.IsEmpty);
        Assert.Equal(["M"], lost.ToArray());
        Assert.Equal([true, false], background.ToArray());
    }

    [Fact]
    public async Task Charge_sessions_have_their_own_connection_limit()
    {
        await _host.DisposeAsync();
        _host = new DeckApiHost(new DeckHostOptions { BindAddress = IPAddress.Loopback, Port = 0, MaxConnections = 1 }, _server,
            new DeckDeviceAuthorizer(_dir.File("sunshine_state.json"), _devices), _profiles);
        _host.Start();
        using var charge = await OpenCharge(_monitor, enabled: false);
        using var mode = await Connect(_monitor, DeckHostOptions.ModePath);    // şarj oturumu yer kaplamaz
        await Hello(mode);
        await Recv(mode);
        await Assert.ThrowsAnyAsync<Exception>(() => Connect(_deck, DeckHostOptions.ModePath));
        await Assert.ThrowsAnyAsync<Exception>(() => Connect(_deck, DeckHostOptions.ChargePath));
    }

    [Fact]
    public async Task Shortcut_list_does_not_reveal_targets()
    {
        using var ws = await Connect(_deck);
        await Hello(ws);
        await Recv(ws);
        await Send(ws, "shortcut.list", new { });
        var s = (await Recv(ws)).GetProperty("payload").GetProperty("shortcuts")[0];
        Assert.Equal("Proje", s.GetProperty("title").GetString());
        Assert.Equal("folder", s.GetProperty("kind").GetString());
        Assert.DoesNotContain("gizli", s.GetRawText());
    }

    [Theory]
    [InlineData("127.0.0.1", true)] [InlineData("192.168.1.20", true)] [InlineData("10.0.0.5", true)] [InlineData("172.20.1.1", true)]
    [InlineData("169.254.3.3", true)] [InlineData("fe80::1", true)] [InlineData("fd12::1", true)] [InlineData("::ffff:192.168.1.2", true)]
    [InlineData("8.8.8.8", false)] [InlineData("100.64.1.1", false)] [InlineData("172.32.0.1", false)] [InlineData("2001:db8::1", false)]
    public void Only_local_network_addresses_are_accepted(string ip, bool lan) => Assert.Equal(lan, DeckApiHost.IsLanAddress(IPAddress.Parse(ip)));

    [Fact]
    public void Upgrade_request_is_validated()
    {
        const string ok = "GET /deck/v1 HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: keep-alive, Upgrade\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==";
        Assert.True(DeckApiHost.TryGetUpgradeKey(ok, out var key));
        Assert.Equal("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", DeckApiHost.AcceptKey(key));   // RFC 6455 örneği
        Assert.False(DeckApiHost.TryGetUpgradeKey(ok.Replace("/deck/v1", "/admin"), out _));
        Assert.False(DeckApiHost.TryGetUpgradeKey(ok.Replace("Version: 13", "Version: 8"), out _));
    }
}
