using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Devices.Sessions;

/// <summary>
/// Bir kullanım modunun motordaki karşılığı. Etkinleştirme ve devre dışı bırakma idempotenttir:
/// motor zaten istenen durumdaysa çağrı yapılmaz. Akışı tablet başlattığı için "etkin" mod,
/// cihazın bağlanabileceği yapılandırmanın kurulu olması demektir; PC akış başlatmaz.
/// </summary>
public interface IModeSession
{
    DeviceMode Mode { get; }
    Task ActivateAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default);
    Task DeactivateAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default);
}

/// <summary>Monitör: tam girdi izni + her bağlantıda sanal ekran. Bırakılırken açık oturum kapatılır.</summary>
public sealed class MonitorSession : IModeSession
{
    public static readonly MonitorSession Instance = new();
    public DeviceMode Mode => DeviceMode.Monitor;

    public Task ActivateAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default) =>
        d.IsMonitorConfigured ? Task.CompletedTask : engine.ConfigureAsMonitorAsync(d, null, ct);

    public Task DeactivateAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default) =>
        d.Connected ? engine.DisconnectAsync(d.Uuid, ct) : Task.CompletedTask;
}

/// <summary>
/// Deck: yayın motorunu kullanmaz; Deck bağlantısı motordan bağımsız DeckApiHost üzerinden kurulur. Motor tarafında
/// en düşük yetki uygulanır: eşleşme kalır, akış izinleri ve sanal ekran kapatılır (ad, görüntü modu, do/undo korunur).
/// Deck'e erişim izni profildeki mod (Deck) ile verilir, motor izinleriyle değil.
/// </summary>
public sealed class DeckSession : IModeSession
{
    public static readonly DeckSession Instance = new();
    public DeviceMode Mode => DeviceMode.Deck;

    public Task ActivateAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default) =>
        IdleSession.Instance.ActivateAsync(engine, d, ct);

    public Task DeactivateAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>Kullanılmıyor: eşleşme (sertifika) kalır, tüm izinler ve sanal ekran kapatılır; cihaz akış alamaz.</summary>
public sealed class IdleSession : IModeSession
{
    public static readonly IdleSession Instance = new();
    public DeviceMode Mode => DeviceMode.None;

    public Task ActivateAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default) =>
        d.Perm == 0 && !d.AlwaysVirtualDisplay ? Task.CompletedTask : engine.RevokeAccessAsync(d, ct);

    public Task DeactivateAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default) => Task.CompletedTask;
}
