using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Devices.Sessions;
using Xunit;
using static MyG.MobileMonitor.Tests.RecordingEngine;

namespace MyG.MobileMonitor.Tests;

public sealed class DeviceSessionManagerTests
{
    readonly RecordingEngine _engine = new();
    readonly DeviceSessionManager _sm = new();

    [Fact]
    public async Task Monitor_to_none_disconnects_live_session_then_revokes()
    {
        _engine.Devices.Add(Monitor("A", connected: true));
        await _sm.SwitchAsync(_engine, _engine.Devices[0], DeviceMode.Monitor, DeviceMode.None);
        Assert.Equal(new[] { "disconnect:A", "revoke:A" }, _engine.Calls);
    }

    [Fact]
    public async Task Monitor_to_none_without_session_only_revokes()
    {
        _engine.Devices.Add(Monitor("A"));
        await _sm.SwitchAsync(_engine, _engine.Devices[0], DeviceMode.Monitor, DeviceMode.None);
        Assert.Equal(new[] { "revoke:A" }, _engine.Calls);
    }

    [Fact]
    public async Task None_to_monitor_configures_once()
    {
        _engine.Devices.Add(Unconfigured("A"));
        await _sm.SwitchAsync(_engine, _engine.Devices[0], DeviceMode.None, DeviceMode.Monitor);
        Assert.Equal(new[] { "configure:A" }, _engine.Calls);
    }

    [Fact]
    public async Task Same_mode_is_idempotent()
    {
        _engine.Devices.Add(Monitor("A", connected: true));
        _engine.Devices.Add(Unconfigured("B"));
        await _sm.SwitchAsync(_engine, _engine.Devices[0], DeviceMode.Monitor, DeviceMode.Monitor);
        await _sm.SwitchAsync(_engine, _engine.Devices[1], DeviceMode.None, DeviceMode.None);
        Assert.Empty(_engine.Calls);
    }

    [Fact]
    public async Task Same_mode_monitor_repairs_missing_permissions()
    {
        _engine.Devices.Add(Unconfigured("A"));
        await _sm.SwitchAsync(_engine, _engine.Devices[0], DeviceMode.Monitor, DeviceMode.Monitor);
        Assert.Equal(new[] { "configure:A" }, _engine.Calls);
    }

    [Fact]
    public async Task Failed_activation_rolls_back_to_previous_mode()
    {
        _engine.Devices.Add(Monitor("A"));
        _engine.RevokeError = new InvalidOperationException("motor");
        // Monitör → Kullanılmıyor başarısız: monitör yapılandırması zaten kurulu, ek çağrı yok, hata iletilir.
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sm.SwitchAsync(_engine, _engine.Devices[0], DeviceMode.Monitor, DeviceMode.None));
        Assert.Equal(new[] { "revoke:A" }, _engine.Calls);
        Assert.True(_engine.Devices[0].IsMonitorConfigured);
    }

    [Fact]
    public async Task Failed_monitor_activation_leaves_unused_device_untouched()
    {
        var d = new MyG.MobileMonitor.Services.PairedDevice("A", "T", 5, false);   // varsayılan eşleştirme izinleri
        _engine.Devices.Add(d);
        _engine.ConfigureError = new InvalidOperationException("motor");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sm.SwitchAsync(_engine, d, DeviceMode.None, DeviceMode.Monitor));
        Assert.Equal(new[] { "configure:A" }, _engine.Calls);   // rollback izinleri kendiliğinden kısmaz
    }

    [Fact]
    public async Task Monitor_to_deck_closes_stream_then_revokes_engine_access()
    {
        _engine.Devices.Add(Monitor("A", connected: true));
        await _sm.SwitchAsync(_engine, _engine.Devices[0], DeviceMode.Monitor, DeviceMode.Deck);
        Assert.Equal(new[] { "disconnect:A", "revoke:A" }, _engine.Calls);
    }

    [Fact]
    public async Task Deck_to_monitor_configures_and_rolls_back_to_deck_on_failure()
    {
        _engine.Devices.Add(Unconfigured("A"));
        _engine.ConfigureError = new InvalidOperationException("motor");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sm.SwitchAsync(_engine, _engine.Devices[0], DeviceMode.Deck, DeviceMode.Monitor));
        Assert.Equal(new[] { "configure:A" }, _engine.Calls);   // Deck zaten en düşük yetkide: geri alma motora dokunmaz
    }

    [Fact]
    public async Task Concurrent_switches_on_same_device_are_serialized()
    {
        var slow = new GateEngine();
        slow.Devices.Add(Unconfigured("A"));
        var first = _sm.SwitchAsync(slow, slow.Devices[0], DeviceMode.None, DeviceMode.Monitor);
        var second = _sm.SwitchAsync(slow, slow.Devices[0], DeviceMode.None, DeviceMode.Monitor);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(1, slow.InFlight);
        slow.Release.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(1, slow.MaxInFlight);
    }

    sealed class GateEngine : MyG.MobileMonitor.Services.IEngineClient
    {
        public List<MyG.MobileMonitor.Services.PairedDevice> Devices { get; } = new();
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int _inFlight;
        public int InFlight => Volatile.Read(ref _inFlight);
        public int MaxInFlight { get; private set; }

        public async Task ConfigureAsMonitorAsync(MyG.MobileMonitor.Services.PairedDevice d, string? newName = null, CancellationToken ct = default)
        {
            var n = Interlocked.Increment(ref _inFlight);
            MaxInFlight = Math.Max(MaxInFlight, n);
            await Release.Task;
            Interlocked.Decrement(ref _inFlight);
        }
        public Task<List<MyG.MobileMonitor.Services.PairedDevice>> GetDevicesAsync(CancellationToken ct = default) => Task.FromResult(Devices.ToList());
        public Task RenameAsync(MyG.MobileMonitor.Services.PairedDevice d, string newName, CancellationToken ct = default) => Task.CompletedTask;
        public Task RevokeAccessAsync(MyG.MobileMonitor.Services.PairedDevice d, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync(string uuid, CancellationToken ct = default) => Task.CompletedTask;
        public Task UnpairAsync(string uuid, CancellationToken ct = default) => Task.CompletedTask;
    }
}
