using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Services;
using Xunit;
using static MyG.MobileMonitor.Tests.RecordingEngine;

namespace MyG.MobileMonitor.Tests;

public sealed class DeviceInventoryTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly RecordingEngine _engine = new();
    readonly DeviceInventory _inv;

    public DeviceInventoryTests() => _inv = new DeviceInventory(new DeviceProfileStore(_dir.File("devices.json")));
    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Refresh_is_read_only_even_for_unconfigured_devices()
    {
        _engine.Devices.AddRange([Unconfigured("A"), Monitor("B")]);
        await _inv.ReadAsync(_engine);
        await _inv.ReadAsync(_engine);
        Assert.All(_engine.Calls, c => Assert.Equal("list", c));
        Assert.False(_engine.Devices[0].IsMonitorConfigured);
    }

    [Fact]
    public async Task Legacy_migration_keeps_existing_monitor_devices_working()
    {
        _engine.Devices.AddRange([Monitor("A"), Unconfigured("B")]);
        var entries = await _inv.ReadAsync(_engine);

        var a = entries.Single(e => e.Uuid == "A");
        Assert.Equal(DeviceMode.Monitor, a.Mode);
        Assert.Equal(DeviceLifecycleState.Paired, a.State);
        Assert.Equal(DeviceProfileOrigin.LegacyMigration, a.Profile!.Origin);

        var b = entries.Single(e => e.Uuid == "B");
        Assert.Null(b.Profile);
        Assert.Equal(DeviceLifecycleState.NeedsAttention, b.State);
        Assert.True(b.CanSetupMonitor);
    }

    [Fact]
    public async Task Devices_paired_after_migration_get_no_automatic_profile()
    {
        await _inv.ReadAsync(_engine);   // ilk çalıştırma: cihaz yok, migration tamamlanır
        _engine.Devices.Add(Monitor("NEW"));
        var e = Assert.Single(await _inv.ReadAsync(_engine));
        Assert.Null(e.Profile);
        Assert.Equal(DeviceLifecycleState.NeedsAttention, e.State);
    }

    [Fact]
    public void Classification_uses_real_engine_state()
    {
        var profile = new DeviceProfile { DeviceId = "A", DisplayName = "a", PreferredMode = DeviceMode.Monitor };
        Assert.Equal(DeviceLifecycleState.ActiveMonitor, DeviceInventory.Classify(Monitor("A", connected: true), profile).State);
        Assert.Equal(DeviceLifecycleState.Paired, DeviceInventory.Classify(Monitor("A"), profile).State);

        var missing = DeviceInventory.Classify(Unconfigured("A"), profile);
        Assert.Equal(DeviceLifecycleState.NeedsAttention, missing.State);
        Assert.True(missing.CanSetupMonitor);

        var deck = DeviceInventory.Classify(Unconfigured("A"), new DeviceProfile { DeviceId = "A", DisplayName = "a", PreferredMode = DeviceMode.Deck });
        Assert.Equal(DeviceLifecycleState.Paired, deck.State);
        Assert.False(deck.CanSetupMonitor);
    }

    [Fact]
    public async Task Explicit_setup_configures_engine_then_saves_profile()
    {
        _engine.Devices.Add(Unconfigured("A"));
        await _inv.SetupAsMonitorAsync(_engine, _engine.Devices[0], DeviceProfileOrigin.UserSetup);
        Assert.Contains("configure:A", _engine.Calls);
        Assert.Equal(DeviceMode.Monitor, _inv.Store.Get("A")!.PreferredMode);
    }

    [Fact]
    public async Task Failed_engine_setup_writes_no_profile()
    {
        _engine.Devices.Add(Unconfigured("A"));
        _engine.ConfigureError = new InvalidOperationException("motor hata");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _inv.SetupAsMonitorAsync(_engine, _engine.Devices[0], DeviceProfileOrigin.UserSetup));
        Assert.Null(_inv.Store.Get("A"));
    }

    [Fact]
    public async Task Closed_pairing_window_configures_nothing()
    {
        _engine.Devices.Add(Unconfigured("A"));
        var results = await _inv.CompleteUserInitiatedPairingsAsync(_engine, new PairingConsentTracker());
        Assert.Empty(results);
        Assert.Empty(_engine.Calls);
    }

    [Fact]
    public async Task Open_window_configures_only_devices_paired_during_it()
    {
        _engine.Devices.Add(Unconfigured("OLD"));
        var consent = new PairingConsentTracker();
        consent.Begin(["OLD"], TimeSpan.FromMinutes(2));
        _engine.Devices.Add(Unconfigured("NEW"));

        var r = Assert.Single(await _inv.CompleteUserInitiatedPairingsAsync(_engine, consent));
        Assert.Equal("NEW", r.Device.Uuid);
        Assert.Null(r.Error);
        Assert.DoesNotContain("configure:OLD", _engine.Calls);
        Assert.Equal(DeviceProfileOrigin.UserPairing, _inv.Store.Get("NEW")!.Origin);

        _engine.Calls.Clear();
        Assert.Empty(await _inv.CompleteUserInitiatedPairingsAsync(_engine, consent));   // ikinci kez kurulmaz
        Assert.DoesNotContain(_engine.Calls, c => c.StartsWith("configure"));
    }

    [Fact]
    public async Task Rename_preserves_engine_settings_and_updates_profile()
    {
        _engine.Devices.Add(Monitor("A"));
        await _inv.ReadAsync(_engine);   // migration -> profil
        await _inv.RenameAsync(_engine, _engine.Devices[0], "  Salon tableti ");
        Assert.Contains("rename:A:Salon tableti", _engine.Calls);
        Assert.DoesNotContain(_engine.Calls, c => c.StartsWith("configure"));
        Assert.Equal("Salon tableti", _inv.Store.Get("A")!.DisplayName);
        await Assert.ThrowsAsync<ArgumentException>(() => _inv.RenameAsync(_engine, _engine.Devices[0], "  "));
    }

    [Fact]
    public async Task Unpair_revokes_engine_pairing_and_removes_profile()
    {
        _engine.Devices.Add(Monitor("A"));
        await _inv.ReadAsync(_engine);
        await _inv.UnpairAsync(_engine, _engine.Devices[0]);
        Assert.Contains("unpair:A", _engine.Calls);
        Assert.Null(_inv.Store.Get("A"));
    }
}

public sealed class UsbTrustTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly DeviceInventory _inv;

    public UsbTrustTests() => _inv = new DeviceInventory(new DeviceProfileStore(_dir.File("devices.json")));
    public void Dispose() => _dir.Dispose();

    void Profile(string id, string? serial = null) =>
        _inv.Store.Upsert(new DeviceProfile { DeviceId = id, DisplayName = id, PreferredMode = DeviceMode.Monitor, UsbSerial = serial });

    [Fact]
    public void Unlinked_serial_is_not_trusted()
    {
        Profile("TAB");
        Assert.False(_inv.IsTrustedUsbSerial("SER1", ["TAB"]));
    }

    [Fact]
    public void Linked_serial_is_trusted_only_while_engine_pairing_exists()
    {
        Profile("TAB", "SER1");
        Assert.True(_inv.IsTrustedUsbSerial("SER1", ["TAB"]));
        Assert.False(_inv.IsTrustedUsbSerial("SER1", []));   // motorda eşleşme kaldırıldı
    }

    [Fact]
    public async Task Unpair_removes_usb_trust()
    {
        var engine = new RecordingEngine();
        engine.Devices.Add(RecordingEngine.Monitor("TAB"));
        Profile("TAB", "SER1");
        await _inv.UnpairAsync(engine, engine.Devices[0]);
        Assert.False(_inv.IsTrustedUsbSerial("SER1", ["TAB"]));
    }

    [Fact]
    public void Linking_moves_serial_to_single_profile()
    {
        Profile("A", "SER1");
        Profile("B");
        Assert.True(_inv.LinkUsbSerial("SER1", "B"));
        Assert.Null(_inv.Store.Get("A")!.UsbSerial);
        Assert.Equal("SER1", _inv.Store.Get("B")!.UsbSerial);
        Assert.False(_inv.LinkUsbSerial("SER2", "YOK"));
    }

    [Fact]
    public void Link_candidate_requires_exactly_one_newly_connected_unlinked_device()
    {
        var withProfile = new DeviceProfile { DeviceId = "x", DisplayName = "x", PreferredMode = DeviceMode.Monitor };
        DeviceEntry E(string id, bool connected, string? serial = null) =>
            DeviceInventory.Classify(RecordingEngine.Monitor(id, connected: connected),
                new DeviceProfile { DeviceId = id, DisplayName = id, PreferredMode = DeviceMode.Monitor, UsbSerial = serial });

        var before = new HashSet<string> { "OLD" };
        Assert.Equal("NEW", DeviceInventory.PickUsbLinkCandidate([E("OLD", true), E("NEW", true), E("OFF", false)], before));
        Assert.Null(DeviceInventory.PickUsbLinkCandidate([E("N1", true), E("N2", true)], before));          // belirsiz
        Assert.Null(DeviceInventory.PickUsbLinkCandidate([E("N1", true, "SER9")], before));                 // zaten bağlı
    }
}
