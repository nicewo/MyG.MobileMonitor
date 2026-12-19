namespace MyG.MobileMonitor.Devices;

public enum DeviceMode { None, Monitor, Deck }

public enum DeviceTransport { Auto, Wifi, Usb }

/// <summary>Cihazın anlık yaşam döngüsü durumu. Kalıcı değildir; her yenilemede gerçek kaynaktan hesaplanır.</summary>
public enum DeviceLifecycleState { Discovered, Paired, Connecting, ActiveMonitor, ActiveDeck, Offline, NeedsAttention }

/// <summary>Profilin nasıl oluştuğu — denetim ve migration için.</summary>
public enum DeviceProfileOrigin { UserPairing, UserSetup, LegacyMigration }

/// <summary>
/// Kullanıcının cihaz başına verdiği kalıcı tercih. Anlık oturum durumu burada tutulmaz.
/// <see cref="DeviceId"/> eşleştirmede motorun atadığı ve her bağlantıda istemci sertifikasıyla
/// doğrulanan kimliktir; IP, hostname veya mDNS adı asla kimlik olarak kullanılmaz.
/// </summary>
public sealed class DeviceProfile
{
    public const int CurrentVersion = 2;   // v2: otomatik başlatma/yeniden bağlanma politikası

    public required string DeviceId { get; init; }
    public required string DisplayName { get; set; }
    public DeviceMode PreferredMode { get; set; }
    public bool AutoStartWhenDiscovered { get; set; }
    public DeviceTransport PreferredTransport { get; set; } = DeviceTransport.Auto;
    public bool AutoReconnect { get; set; }
    public bool StartWithWindows { get; set; }
    public DeviceTransport? LastKnownTransport { get; set; }

    /// <summary>
    /// Bu profile bağlı USB (adb) seri numarası. Kimlik değildir: USB'de onaysız bağlantı yalnızca bu bağ
    /// varsa ve cihaz motorda hâlâ (sertifikayla) eşleşmişse yapılır. Bağ, kullanıcı onayından sonra kurulur.
    /// </summary>
    public string? UsbSerial { get; set; }
    public DeviceProfileOrigin Origin { get; init; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public int ProfileVersion { get; set; } = CurrentVersion;

    public DeviceProfile Clone() => (DeviceProfile)MemberwiseClone();
}
