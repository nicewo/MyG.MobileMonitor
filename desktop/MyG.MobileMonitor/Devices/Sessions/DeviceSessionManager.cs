using System.Collections.Concurrent;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Devices.Sessions;

/// <summary>
/// Cihaz başına mod geçişlerini sıralar. Geçiş: eski modu bırak → yeni modu etkinleştir; etkinleştirme
/// başarısızsa eski mod yeniden etkinleştirilir (rollback) ve hata yukarı iletilir, profil değişmez.
/// Aynı cihaza eşzamanlı iki geçiş birbirini beklemek zorundadır; farklı cihazlar paralel ilerler.
/// </summary>
public sealed class DeviceSessionManager
{
    readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

    public static IModeSession For(DeviceMode mode) => mode switch
    {
        DeviceMode.Monitor => MonitorSession.Instance,
        DeviceMode.None => IdleSession.Instance,
        DeviceMode.Deck => DeckSession.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Bilinmeyen kullanım modu."),
    };

    public async Task SwitchAsync(IEngineClient engine, PairedDevice d, DeviceMode from, DeviceMode to, CancellationToken ct = default)
    {
        var target = For(to);                                        // desteklenmeyen hedef: hiçbir şeye dokunmadan reddet
        if (from == to && to == DeviceMode.None) return;             // seçilmemiş/kullanılmayan cihaza sürpriz izin değişikliği yok
        var source = For(from);

        var gate = _gates.GetOrAdd(d.Uuid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (from == to) { await target.ActivateAsync(engine, d, ct); return; }   // ör. Monitör ama izin eksik → onar
            await source.DeactivateAsync(engine, d, ct);
            try { await target.ActivateAsync(engine, d, ct); }
            catch when (from == DeviceMode.None) { throw; }   // kullanılmayan cihaz: geri alırken izinlere dokunma
            catch
            {
                try { await source.ActivateAsync(engine, d, CancellationToken.None); } catch { /* asıl hata önemli */ }
                throw;
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>Eşleşmesi kaldırılan cihazın kilidini bırakır.</summary>
    public void Forget(string uuid) => _gates.TryRemove(uuid, out _);
}
