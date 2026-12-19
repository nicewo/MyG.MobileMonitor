namespace MyG.MobileMonitor.Services;

/// <summary>Cihaz yönetiminin motordan kullandığı işlemler (test edilebilirlik için soyutlama).</summary>
public interface IEngineClient
{
    /// <summary>Eşleşmiş cihaz envanteri (named_certs). Ağ keşfi değildir.</summary>
    Task<List<PairedDevice>> GetDevicesAsync(CancellationToken ct = default);
    Task ConfigureAsMonitorAsync(PairedDevice d, string? newName = null, CancellationToken ct = default);
    Task RenameAsync(PairedDevice d, string newName, CancellationToken ct = default);
    /// <summary>Eşleşmeyi korur; tüm izinleri ve sanal ekranı kapatır (ad, görüntü modu, do/undo korunur).</summary>
    Task RevokeAccessAsync(PairedDevice d, CancellationToken ct = default);
    Task DisconnectAsync(string uuid, CancellationToken ct = default);
    Task UnpairAsync(string uuid, CancellationToken ct = default);
}
