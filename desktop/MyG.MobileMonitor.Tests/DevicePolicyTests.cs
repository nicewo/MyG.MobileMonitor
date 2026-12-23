using MyG.MobileMonitor.Devices;
using Xunit;
using static MyG.MobileMonitor.Tests.RecordingEngine;

namespace MyG.MobileMonitor.Tests;

public sealed class DevicePolicyTests
{
    static DeviceProfile Profile(string id, string? serial = "SER1", DeviceMode mode = DeviceMode.Monitor, bool auto = true,
        bool reconnect = true, DeviceTransport transport = DeviceTransport.Auto) => new()
    {
        DeviceId = id, DisplayName = "Tablet", PreferredMode = mode, AutoStartWhenDiscovered = auto,
        AutoReconnect = reconnect, PreferredTransport = transport, UsbSerial = serial,
    };

    static DeviceEntry Entry(DeviceProfile p, bool configured = true) =>
        DeviceInventory.Classify(configured ? Monitor(p.DeviceId) : Unconfigured(p.DeviceId), p);

    [Fact]
    public void Unlinked_serial_is_unknown() =>
        Assert.Equal(UsbTrust.Unknown, DevicePolicyService.EvaluateUsb("OTHER", [Entry(Profile("A"))]).Trust);

    [Fact]
    public void Profile_of_unpaired_device_gives_no_trust() =>
        Assert.Equal(UsbTrust.Unknown, DevicePolicyService.EvaluateUsb("SER1", []).Trust);

    [Fact]
    public void All_conditions_met_allows_auto_start()
    {
        var d = DevicePolicyService.EvaluateUsb("SER1", [Entry(Profile("A"))]);
        Assert.Equal(UsbTrust.KnownAuto, d.Trust);
        Assert.True(d.AutoReconnect);
        Assert.Equal("A", d.DeviceId);
    }

    [Theory]
    [InlineData(false, DeviceTransport.Auto, true, true)]     // otomatik başlatma kapalı → elle bağlanabilir
    [InlineData(true, DeviceTransport.Wifi, true, true)]      // Wi-Fi tercih → elle bağlanabilir
    [InlineData(true, DeviceTransport.Auto, false, false)]    // izinler eksik → bağlanamaz
    public void Missing_condition_blocks_auto_start(bool auto, DeviceTransport transport, bool configured, bool canConnect)
    {
        var d = DevicePolicyService.EvaluateUsb("SER1", [Entry(Profile("A", auto: auto, transport: transport), configured)]);
        Assert.Equal(UsbTrust.KnownManual, d.Trust);
        Assert.Equal(canConnect, d.CanConnect);
        Assert.False(d.AutoReconnect);
    }

    [Fact]
    public void Non_monitor_mode_cannot_connect()
    {
        var d = DevicePolicyService.EvaluateUsb("SER1", [Entry(Profile("A", mode: DeviceMode.None))]);
        Assert.Equal(UsbTrust.KnownManual, d.Trust);
        Assert.False(d.CanConnect);
    }

    [Fact]
    public void Usb_transport_preference_still_allows_auto() =>
        Assert.Equal(UsbTrust.KnownAuto, DevicePolicyService.EvaluateUsb("SER1", [Entry(Profile("A", transport: DeviceTransport.Usb))]).Trust);
}

public sealed class ReconnectBackoffTests
{
    readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Delays_grow_and_stop_after_max_failures()
    {
        var b = new ReconnectBackoff(_time);
        Assert.True(b.CanAttempt("S", out _));

        b.Failure("S");
        Assert.False(b.CanAttempt("S", out var w));
        Assert.Equal(TimeSpan.FromSeconds(5), w);
        _time.Now += TimeSpan.FromSeconds(5);
        Assert.True(b.CanAttempt("S", out _));

        b.Failure("S");
        b.CanAttempt("S", out w);
        Assert.Equal(TimeSpan.FromSeconds(15), w);

        for (int i = 2; i < ReconnectBackoff.MaxFailures; i++) b.Failure("S");
        _time.Now += TimeSpan.FromHours(1);
        Assert.False(b.CanAttempt("S", out _));
        Assert.True(b.IsExhausted("S"));
    }

    [Fact]
    public void Reset_and_unplug_clear_the_counter()
    {
        var b = new ReconnectBackoff(_time);
        b.Failure("S"); b.Failure("T");
        b.Reset("S");
        Assert.True(b.CanAttempt("S", out _));
        b.RetainOnly(new HashSet<string>());
        Assert.Equal(0, b.Failures("T"));
    }
}

public sealed class DiscoveryRegistryTests
{
    readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));

    static UsbDecision Decide(string serial) => serial switch
    {
        "AUTO" => new(UsbTrust.KnownAuto, true, true, "A", "Mutfak", "otomatik başlatılır"),
        "MAN" => new(UsbTrust.KnownManual, true, false, "B", "Salon", "otomatik başlatma kapalı"),
        "BLK" => new(UsbTrust.KnownManual, false, false, "C", "Oda", "kullanım modu Monitör değil"),
        _ => UsbDecision.Unknown,
    };

    [Fact]
    public void Auto_devices_stay_out_and_states_are_mapped()
    {
        var r = new DiscoveryRegistry(_time);
        var list = r.Update([
            new("AUTO", "device", "Tab A"), new("MAN", "device", "Tab B"), new("BLK", "device", "Tab C"),
            new("NEW", "device", "Redmi"), new("UNA", "unauthorized", null),
        ], Decide);

        Assert.DoesNotContain(list, d => d.Serial == "AUTO");
        Assert.Equal(DiscoveredState.KnownManual, list.Single(d => d.Serial == "MAN").State);
        Assert.True(list.Single(d => d.Serial == "MAN").CanConnect);
        Assert.False(list.Single(d => d.Serial == "BLK").HasAction);
        Assert.True(list.Single(d => d.Serial == "NEW").CanPair);
        var una = list.Single(d => d.Serial == "UNA");
        Assert.Equal(DiscoveredState.Unauthorized, una.State);
        Assert.False(una.HasAction);
    }

    [Fact]
    public void Discovery_never_calls_policy_for_unready_devices_and_keeps_first_seen()
    {
        var r = new DiscoveryRegistry(_time);
        var asked = new List<string>();
        UsbDecision Spy(string s) { asked.Add(s); return UsbDecision.Unknown; }

        var first = r.Update([new("NEW", "device", "Redmi"), new("OFF", "offline", null)], Spy).Single(d => d.Serial == "NEW").FirstSeenUtc;
        _time.Now += TimeSpan.FromMinutes(1);
        var again = r.Update([new("NEW", "device", "Redmi")], Spy);
        Assert.Equal(first, again.Single().FirstSeenUtc);
        Assert.DoesNotContain("OFF", asked);

        Assert.Empty(r.Update([], Spy));
        _time.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(_time.Now, r.Update([new("NEW", "device", "Redmi")], Spy).Single().FirstSeenUtc);   // yeniden takıldı
    }
}

public sealed class DeviceSettingsTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly RecordingEngine _engine = new();
    readonly DeviceInventory _inv;

    public DeviceSettingsTests() => _inv = new DeviceInventory(new DeviceProfileStore(_dir.File("devices.json")));
    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Monitor_on_unconfigured_device_configures_engine_first()
    {
        _engine.Devices.Add(Unconfigured("A"));
        var p = await _inv.ApplySettingsAsync(_engine, _engine.Devices[0], new(DeviceMode.Monitor, true, true, DeviceTransport.Usb));
        Assert.Contains("configure:A", _engine.Calls);
        Assert.True(p.AutoStartWhenDiscovered);
        Assert.Equal(DeviceTransport.Usb, _inv.Store.Get("A")!.PreferredTransport);
    }

    [Fact]
    public async Task Failed_engine_setup_leaves_profile_untouched()
    {
        _engine.Devices.Add(Unconfigured("A"));
        _engine.ConfigureError = new InvalidOperationException("motor");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _inv.ApplySettingsAsync(_engine, _engine.Devices[0], new(DeviceMode.Monitor, true, true, DeviceTransport.Auto)));
        Assert.Null(_inv.Store.Get("A"));
    }

    [Fact]
    public async Task Mode_none_revokes_engine_access_and_disables_auto_start()
    {
        _engine.Devices.Add(Monitor("A"));
        _inv.Store.Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "T", PreferredMode = DeviceMode.Monitor, AutoStartWhenDiscovered = true, UsbSerial = "S" });
        var p = await _inv.ApplySettingsAsync(_engine, _engine.Devices[0], new(DeviceMode.None, true, false, DeviceTransport.Auto), unlinkUsb: true);
        Assert.Equal(new[] { "revoke:A" }, _engine.Calls);
        Assert.False(p.AutoStartWhenDiscovered);
        Assert.Null(_inv.Store.Get("A")!.UsbSerial);
    }

    [Fact]
    public async Task Deck_drops_monitor_access_and_stores_deck_settings()
    {
        _engine.Devices.Add(Monitor("A", connected: true));
        _inv.Store.Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "T", PreferredMode = DeviceMode.Monitor, AutoStartWhenDiscovered = true });
        var p = await _inv.ApplySettingsAsync(_engine, _engine.Devices[0], new(DeviceMode.Deck, true, false, DeviceTransport.Auto, CanEditDeck: true));
        Assert.Equal(new[] { "disconnect:A", "revoke:A" }, _engine.Calls);
        Assert.Equal(DeviceMode.Deck, p.PreferredMode);
        Assert.False(p.AutoStartWhenDiscovered);   // USB'de otomatik yayın yalnız Monitör'de
        Assert.True(_inv.Store.Get("A")!.CanEditDeck);
        Assert.Null(p.DeckProfileId);               // varsayılan ortak profil
    }

    [Fact]
    public async Task Mode_change_does_not_reenable_revoked_pc_control()
    {
        _engine.Devices.Add(Monitor("A", connected: false));
        _inv.Store.Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "T", PreferredMode = DeviceMode.Monitor, CanControlPc = false });
        Assert.False((await _inv.ChangeModeAsync(_engine, _engine.Devices[0], DeviceMode.Deck)).CanControlPc);
    }

    [Fact]
    public async Task Card_mode_change_keeps_other_preferences()
    {
        _engine.Devices.Add(Unconfigured("A"));
        _inv.Store.Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "T", PreferredMode = DeviceMode.Deck, CanEditDeck = true, PreferredTransport = DeviceTransport.Wifi });
        var p = await _inv.ChangeModeAsync(_engine, _engine.Devices[0], DeviceMode.Monitor);
        Assert.Contains("configure:A", _engine.Calls);
        Assert.Equal(DeviceMode.Monitor, p.PreferredMode);
        Assert.True(p.AutoStartWhenDiscovered && p.AutoReconnect);   // açık kurulumla aynı varsayılanlar
        Assert.Equal(DeviceTransport.Wifi, p.PreferredTransport);
        Assert.True(p.CanEditDeck);                                     // Deck izni korunur, yalnız Deck modunda geçerli

        _engine.Calls.Clear();
        _engine.ConfigureError = null;
        p = await _inv.ChangeModeAsync(_engine, _engine.Devices[0], DeviceMode.Deck);
        Assert.Equal(new[] { "revoke:A" }, _engine.Calls);
        Assert.Equal(DeviceMode.Deck, p.PreferredMode);
        Assert.False(p.AutoStartWhenDiscovered);
        Assert.True(p.CanControlPc);                                    // kart onayında kabul edilir
    }

    [Fact]
    public async Task Explicit_monitor_setup_enables_auto_start_for_known_usb()
    {
        _engine.Devices.Add(Unconfigured("A"));
        await _inv.SetupAsMonitorAsync(_engine, _engine.Devices[0], DeviceProfileOrigin.UserSetup);
        var p = _inv.Store.Get("A")!;
        Assert.True(p.AutoStartWhenDiscovered);
        Assert.True(p.AutoReconnect);
    }

    [Fact]
    public void Schema_v1_monitor_profiles_keep_usb_auto_connect()
    {
        var path = _dir.File("v1.json");
        File.WriteAllText(path, """
        { "SchemaVersion": 1, "LegacyMigrationDone": true, "Devices": [
          { "DeviceId": "A", "DisplayName": "Tab", "PreferredMode": "Monitor", "UsbSerial": "S", "ProfileVersion": 1 },
          { "DeviceId": "B", "DisplayName": "Tel", "PreferredMode": "None", "ProfileVersion": 1 } ] }
        """);
        var store = new DeviceProfileStore(path);
        Assert.Null(store.LoadWarning);
        Assert.True(store.Get("A")!.AutoStartWhenDiscovered);
        Assert.True(store.Get("A")!.AutoReconnect);
        Assert.False(store.Get("B")!.AutoStartWhenDiscovered);
        Assert.Equal(DeviceProfile.CurrentVersion, store.Get("B")!.ProfileVersion);
        Assert.Contains($"\"SchemaVersion\": {DeviceProfileStore.SchemaVersion}", File.ReadAllText(path));   // yükseltme kalıcı
    }
}

public sealed class UsbDebugSettingTests
{
    [Fact]
    public void Usb_debug_setup_is_off_by_default() => Assert.False(new MyG.MobileMonitor.Services.AppSettings().UsbDebugSetup);
}

public sealed class AppSettingsMigrationTests
{
    [Theory]
    [InlineData("""{ "ConnectionMode": "usb" }""", true)]                          // eski USB kullanıcısı: davranış korunur
    [InlineData("""{ "ConnectionMode": "wifi" }""", false)]
    [InlineData("""{ "ConnectionMode": "usb", "UsbDebugSetup": false }""", false)] // kullanıcı kapattıysa kapalı kalır
    public void Old_usb_installs_keep_adb_setup(string json, bool expected) =>
        Assert.Equal(expected, MyG.MobileMonitor.Services.AppSettings.FromJson(json).UsbDebugSetup);

    [Fact]
    public void Charge_overlay_is_off_by_default() => Assert.False(new MyG.MobileMonitor.Services.AppSettings().ShowChargeOverlay);
}
