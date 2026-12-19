using MyG.MobileMonitor.Services;
using static MyG.MobileMonitor.Devices.DeviceLifecycleState;

namespace MyG.MobileMonitor.Devices;

/// <summary>UI'da gösterilen eşleşmiş cihaz: motorun gerçek kaydı + kullanıcının profili + hesaplanan durum.</summary>
public sealed record DeviceEntry(PairedDevice Device, DeviceProfile? Profile, DeviceLifecycleState State, string StatusText)
{
    public string Uuid => Device.Uuid;
    public string Name => Device.Name;
    public DeviceMode Mode => Profile?.PreferredMode ?? DeviceMode.None;
    public bool CanSetupMonitor => State == NeedsAttention && Mode is DeviceMode.None or DeviceMode.Monitor;
}

public sealed record PairingSetupResult(PairedDevice Device, string? Error);

/// <summary>
/// Eşleşmiş cihaz envanteri. Okuma yolu motorda hiçbir ayarı değiştirmez; yapılandırma yalnızca
/// açık kullanıcı eylemleriyle (<see cref="SetupAsMonitorAsync"/>, eşleştirme penceresi) yapılır.
/// </summary>
public sealed class DeviceInventory(DeviceProfileStore store)
{
    public DeviceProfileStore Store { get; } = store;

    /// <summary>Salt okunur: motordan listeyi alır ve profillerle eşler.</summary>
    public async Task<IReadOnlyList<DeviceEntry>> ReadAsync(IEngineClient engine, CancellationToken ct = default)
    {
        var devices = await engine.GetDevicesAsync(ct);
        EnsureLegacyMigration(devices);
        return Build(devices);
    }

    /// <summary>
    /// Geriye uyumluluk: profil deposu olmayan sürümde her eşleşen cihaz otomatik monitör yapılıyordu.
    /// İlk çalıştırmada motorda zaten monitör ayarlı olan cihazlara Monitor profili verilir. Yalnızca
    /// yerel profil dosyasına yazar, motora dokunmaz; bir kez çalışır.
    /// </summary>
    public bool EnsureLegacyMigration(IReadOnlyList<PairedDevice> devices)
    {
        if (Store.LegacyMigrationDone) return false;
        Store.CompleteLegacyMigration(devices
            .Where(d => d.IsMonitorConfigured && !string.IsNullOrEmpty(d.Uuid))
            .Select(d => new DeviceProfile
            {
                DeviceId = d.Uuid,
                DisplayName = d.Name,
                PreferredMode = DeviceMode.Monitor,
                Origin = DeviceProfileOrigin.LegacyMigration,
            }));
        return true;
    }

    public IReadOnlyList<DeviceEntry> Build(IReadOnlyList<PairedDevice> devices) =>
        devices.Select(d => Classify(d, Store.Get(d.Uuid))).ToList();

    public static DeviceEntry Classify(PairedDevice d, DeviceProfile? p) => (p?.PreferredMode ?? DeviceMode.None) switch
    {
        DeviceMode.Monitor when !d.IsMonitorConfigured => new(d, p, NeedsAttention, "Monitör izinleri eksik · yeniden kurulum gerekli"),
        DeviceMode.Monitor when d.Connected => new(d, p, ActiveMonitor, "Monitör olarak bağlı"),
        DeviceMode.Monitor => new(d, p, Paired, "Eşleşti · Monitör modu"),
        DeviceMode.Deck => new(d, p, Paired, "Eşleşti · Deck modu"),
        _ => new(d, p, NeedsAttention, d.Connected ? "Kullanım modu seçilmedi · yayın oturumu açık" : "Kullanım modu seçilmedi"),
    };

    /// <summary>Kullanıcının açık isteğiyle cihazı Monitör olarak kurar. Önce motor; başarısızsa profil yazılmaz.</summary>
    public async Task SetupAsMonitorAsync(IEngineClient engine, PairedDevice d, DeviceProfileOrigin origin, CancellationToken ct = default)
    {
        await engine.ConfigureAsMonitorAsync(d, null, ct);
        var p = Store.Get(d.Uuid) ?? new DeviceProfile { DeviceId = d.Uuid, DisplayName = d.Name, Origin = origin };
        p.PreferredMode = DeviceMode.Monitor;
        p.DisplayName = d.Name;
        Store.Upsert(p);
    }

    /// <summary>Kullanıcının başlattığı eşleştirme penceresinde yeni beliren cihazları Monitör olarak kurar.</summary>
    public async Task<IReadOnlyList<PairingSetupResult>> CompleteUserInitiatedPairingsAsync(
        IEngineClient engine, PairingConsentTracker consent, CancellationToken ct = default)
    {
        if (!consent.IsOpen) return [];
        var devices = await engine.GetDevicesAsync(ct);
        var fresh = consent.TakeNewlyPaired(devices.Select(d => d.Uuid)).ToHashSet(StringComparer.Ordinal);
        var results = new List<PairingSetupResult>();
        foreach (var d in devices.Where(d => fresh.Contains(d.Uuid) && Store.Get(d.Uuid) is null))
        {
            try
            {
                await SetupAsMonitorAsync(engine, d, DeviceProfileOrigin.UserPairing, ct);
                results.Add(new(d, null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                results.Add(new(d, ex.Message));
            }
        }
        return results;
    }

    /// <summary>USB seri numarası bu cihazla eşleşmiş bir profile bağlı ve cihaz motorda hâlâ eşleşmiş mi.</summary>
    public bool IsTrustedUsbSerial(string serial, IEnumerable<string> pairedDeviceIds)
    {
        var ids = pairedDeviceIds.ToHashSet(StringComparer.Ordinal);
        return Store.GetAll().Any(p => p.UsbSerial == serial && ids.Contains(p.DeviceId));
    }

    /// <summary>Seri numarasını profile bağlar; aynı seri başka profilde varsa oradan kaldırılır.</summary>
    public bool LinkUsbSerial(string serial, string deviceId)
    {
        if (Store.Get(deviceId) is not { } target) return false;
        foreach (var other in Store.GetAll().Where(p => p.UsbSerial == serial && p.DeviceId != deviceId))
        {
            other.UsbSerial = null;
            Store.Upsert(other);
        }
        target.UsbSerial = serial;
        Store.Upsert(target);
        return true;
    }

    /// <summary>
    /// Onaylanan USB cihazı zaten eşleşmişse (yeni kayıt oluşmaz) bağ, onaydan sonra yeni bağlanan
    /// cihazla kurulur. Belirsizlikte (birden fazla aday) bağ kurulmaz.
    /// </summary>
    public static string? PickUsbLinkCandidate(IEnumerable<DeviceEntry> entries, IReadOnlySet<string> connectedBefore)
    {
        var c = entries.Where(e => e.Device.Connected && e.Profile is { UsbSerial: null } && !connectedBefore.Contains(e.Uuid)).ToList();
        return c.Count == 1 ? c[0].Uuid : null;
    }

    /// <summary>Yalnızca adı değiştirir; motordaki izin ve sanal ekran ayarları olduğu gibi korunur.</summary>
    public async Task RenameAsync(IEngineClient engine, PairedDevice d, string newName, CancellationToken ct = default)
    {
        newName = newName.Trim();
        if (newName.Length == 0) throw new ArgumentException("Cihaz adı boş olamaz.", nameof(newName));
        await engine.RenameAsync(d, newName, ct);
        if (Store.Get(d.Uuid) is { } p)
        {
            p.DisplayName = newName;
            Store.Upsert(p);
        }
    }

    /// <summary>Eşleşmeyi motorda iptal eder (sertifika kaydı silinir) ve cihaz profilini kaldırır.</summary>
    public async Task UnpairAsync(IEngineClient engine, PairedDevice d, CancellationToken ct = default)
    {
        await engine.UnpairAsync(d.Uuid, ct);
        Store.Remove(d.Uuid);
    }
}
