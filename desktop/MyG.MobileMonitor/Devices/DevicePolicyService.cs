namespace MyG.MobileMonitor.Devices;

/// <summary>USB'de görülen bir seri numarasının profile göre güven düzeyi.</summary>
public enum UsbTrust
{
    /// <summary>Hiçbir eşleşmiş profile bağlı değil: kurulum/eşleştirme yalnızca kullanıcı onayıyla.</summary>
    Unknown,
    /// <summary>Eşleşmiş profile bağlı ama politika otomatik başlatmaya izin vermiyor: kullanıcı "Bağlan" der.</summary>
    KnownManual,
    /// <summary>Tüm koşullar sağlandı: takılınca otomatik bağlanır.</summary>
    KnownAuto,
}

/// <summary>Politika kararı. <see cref="Reason"/> kullanıcıya gösterilir.</summary>
public readonly record struct UsbDecision(UsbTrust Trust, bool CanConnect, bool AutoReconnect, string? DeviceId, string? DeviceName, string Reason)
{
    public static readonly UsbDecision Unknown = new(UsbTrust.Unknown, false, false, null, null, "Eşleşmemiş cihaz");
}

/// <summary>
/// Cihaz başına otomatik davranışların tek karar noktası. Tüm koşullar sağlanmadan otomatik başlatma yapılmaz:
/// profil Monitör modunda, "takılınca otomatik başlat" açık, tercih edilen bağlantı USB'ye izin veriyor,
/// seri numarası profile bağlı ve cihaz motorda hâlâ monitör izinleriyle eşleşmiş olmalı.
/// </summary>
public static class DevicePolicyService
{
    public static UsbDecision EvaluateUsb(string serial, IEnumerable<DeviceEntry> paired)
    {
        var e = paired.FirstOrDefault(x => x.Profile?.UsbSerial == serial);
        if (e?.Profile is not { } p) return UsbDecision.Unknown;

        bool monitorReady = p.PreferredMode == DeviceMode.Monitor && e.Device.IsMonitorConfigured;
        string? block =
            p.PreferredMode != DeviceMode.Monitor ? "kullanım modu Monitör değil"
            : !e.Device.IsMonitorConfigured ? "monitör izinleri eksik"
            : !p.AutoStartWhenDiscovered ? "otomatik başlatma kapalı"
            : p.PreferredTransport == DeviceTransport.Wifi ? "tercih edilen bağlantı Wi-Fi"
            : null;

        return block is null
            ? new(UsbTrust.KnownAuto, true, p.AutoReconnect, p.DeviceId, e.Name, "otomatik başlatılır")
            : new(UsbTrust.KnownManual, monitorReady, false, p.DeviceId, e.Name, block);
    }
}
