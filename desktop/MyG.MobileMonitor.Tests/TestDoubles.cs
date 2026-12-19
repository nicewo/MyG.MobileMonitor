using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Tests;

/// <summary>Motor çağrılarını kaydeden sahte istemci (yalnızca testlerde).</summary>
sealed class RecordingEngine : IEngineClient
{
    public List<PairedDevice> Devices { get; } = new();
    public List<string> Calls { get; } = new();
    public Exception? ConfigureError { get; set; }

    public Task<List<PairedDevice>> GetDevicesAsync(CancellationToken ct = default)
    {
        Calls.Add("list");
        return Task.FromResult(Devices.ToList());
    }

    public Task ConfigureAsMonitorAsync(PairedDevice d, string? newName = null, CancellationToken ct = default)
    {
        Calls.Add($"configure:{d.Uuid}");
        if (ConfigureError is not null) throw ConfigureError;
        var i = Devices.FindIndex(x => x.Uuid == d.Uuid);
        if (i >= 0) Devices[i] = Devices[i] with { Perm = EngineApi.MonitorPerm, AlwaysVirtualDisplay = true };
        return Task.CompletedTask;
    }

    public Task RenameAsync(PairedDevice d, string newName, CancellationToken ct = default)
    {
        Calls.Add($"rename:{d.Uuid}:{newName}");
        return Task.CompletedTask;
    }

    public Exception? RevokeError { get; set; }

    public Task RevokeAccessAsync(PairedDevice d, CancellationToken ct = default)
    {
        Calls.Add($"revoke:{d.Uuid}");
        if (RevokeError is not null) throw RevokeError;
        var i = Devices.FindIndex(x => x.Uuid == d.Uuid);
        if (i >= 0) Devices[i] = Devices[i] with { Perm = 0, AlwaysVirtualDisplay = false, Connected = false };
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(string uuid, CancellationToken ct = default) { Calls.Add($"disconnect:{uuid}"); return Task.CompletedTask; }

    public Task UnpairAsync(string uuid, CancellationToken ct = default)
    {
        Calls.Add($"unpair:{uuid}");
        Devices.RemoveAll(d => d.Uuid == uuid);
        return Task.CompletedTask;
    }

    public static PairedDevice Monitor(string id, string name = "Tablet", bool connected = false) =>
        new(id, name, EngineApi.MonitorPerm, true) { Connected = connected };

    public static PairedDevice Unconfigured(string id, string name = "Telefon") => new(id, name, 0, false);
}

sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}

sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mygmm-tests-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch (IOException) { } }
}
