using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using MyG.MobileMonitor.Devices;

namespace MyG.MobileMonitor.Deck.Host;

/// <summary>
/// Motorun eşleşmiş istemci sertifikaları (<c>sunshine_state.json</c> → <c>root.named_devices[]</c>: <c>uuid</c> + PEM <c>cert</c>).
/// Deck oturumunun kimliği buradan gelir: TLS istemci sertifikasının SHA-256 parmak izi bir kayıtla eşleşmezse bağlantı reddedilir.
/// Eşleşme kaldırılınca motor sertifikayı sildiği için eski kimlik de reddedilir. Motor kapalıyken de dosyadan okunur.
/// </summary>
public static class PairedClientCertificates
{
    public static string Fingerprint(X509Certificate cert) => Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));

    /// <returns>Parmak izi → cihaz kimliği (uuid). Dosya yoksa ya da okunamıyorsa boş (kimse bağlanamaz).</returns>
    public static IReadOnlyDictionary<string, string> Load(string stateFile)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        JsonDocument doc;
        try
        {
            using var fs = new FileStream(stateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            doc = JsonDocument.Parse(fs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return map; }
        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("root", out var root) || !root.TryGetProperty("named_devices", out var devices)
                || devices.ValueKind != JsonValueKind.Array) return map;
            foreach (var d in devices.EnumerateArray())
            {
                if (!d.TryGetProperty("uuid", out var u) || u.GetString() is not { Length: > 0 } uuid) continue;
                if (!d.TryGetProperty("cert", out var c) || c.GetString() is not { Length: > 0 } pem) continue;
                try
                {
                    using var cert = X509Certificate2.CreateFromPem(pem);
                    map.TryAdd(Fingerprint(cert), uuid);
                }
                catch (CryptographicException) { /* bozuk kayıt: atla */ }
            }
        }
        return map;
    }
}

/// <summary>Doğrulanmış Deck oturumu sahibi. Kimlik ve yetkiler PC'deki kayıtlardan gelir, istemcinin beyanından değil.</summary>
public sealed record DeckPrincipal(string DeviceId, string DeviceName, bool CanEditDeck, string? DeckProfileId, string CertificateFingerprint, bool CanControlPc = false);

/// <summary>
/// Bağlantı kabul kararı: sertifika motorda eşleşmiş bir cihaza ait olmalı ve cihazın profili Deck modunda olmalı.
/// Her çağrıda güncel kayıtlar okunur; mod değişikliği ya da eşleşme iptali sonraki bağlantıda hemen geçerlidir.
/// </summary>
public sealed class DeckDeviceAuthorizer(string engineStateFile, DeviceProfileStore profiles)
{
    /// <summary>Mod oturumu: eşleşmiş ve Monitör ya da Deck olarak kullanılan cihaz.</summary>
    public (string DeviceId, string Name, DeviceMode Mode)? AuthorizeModeLink(X509Certificate? clientCert, out string reason)
    {
        if (FindProfile(clientCert, out _, out reason) is not { } p) return null;
        if (p.PreferredMode is not (DeviceMode.Monitor or DeviceMode.Deck)) { reason = "Cihaz PC'de kullanılmıyor olarak ayarlı."; return null; }
        return (p.DeviceId, p.DisplayName, p.PreferredMode);
    }

    /// <summary>
    /// Arka plan şarj oturumu: eşleşmiş ve PC'de profili olan cihaz. "Kullanılmıyor" cihaz da bağlanabilir; bu oturum
    /// yalnız şarj ölçümü taşır ve ancak PC'de şarj göstergesi açıkken istenir.
    /// </summary>
    public (string DeviceId, string Name)? AuthorizeCharge(X509Certificate? clientCert, out string reason) =>
        FindProfile(clientCert, out _, out reason) is { } p ? (p.DeviceId, p.DisplayName) : null;

    /// <summary>Şarj oturumu açabilecek en az bir eşleşmiş cihaz var mı.</summary>
    public bool AnyPaired() => PairedClientCertificates.Load(engineStateFile).Values.Any(id => profiles.Get(id) is not null);

    /// <summary>
    /// Yayınlanan ekranı ve sesin yönünü değiştirebilir mi. İzin PC'de kapatıldıysa hayır; hiç karar verilmediyse Monitör cihazı değiştirebilir,
    /// çünkü yayında zaten fare ve klavye izni taşır.
    /// </summary>
    public bool CanSwitchScreen(X509Certificate? clientCert) =>
        FindProfile(clientCert, out _, out _) is { } p && (p.CanControlPc ?? p.PreferredMode == DeviceMode.Monitor);

    DeviceProfile? FindProfile(X509Certificate? clientCert, out string fp, out string reason)
    {
        fp = reason = "";
        if (clientCert is null) { reason = "İstemci sertifikası yok."; return null; }
        fp = PairedClientCertificates.Fingerprint(clientCert);
        if (!PairedClientCertificates.Load(engineStateFile).TryGetValue(fp, out var uuid)) { reason = "Sertifika eşleşmiş bir cihaza ait değil."; return null; }
        var p = profiles.Get(uuid);
        if (p is null) reason = "Cihazın profili yok.";
        return p;
    }

    public DeckPrincipal? Authorize(X509Certificate? clientCert, out string reason)
    {
        if (FindProfile(clientCert, out var fp, out reason) is not { } p) return null;
        if (p.PreferredMode != DeviceMode.Deck) { reason = "Cihaz Deck modunda değil."; return null; }
        reason = "";
        return new DeckPrincipal(p.DeviceId, p.DisplayName, p.CanEditDeck, p.DeckProfileId, fp, p.CanControlPc == true);
    }
}

/// <summary>Deck sunucu sertifikası: motorun sertifikası (Android bunu eşleştirmede zaten pinledi). Yeni sır üretilmez.</summary>
public static class DeckServerCertificate
{
    public static X509Certificate2 Load(string certPemFile, string keyPemFile)
    {
        using var ephemeral = X509Certificate2.CreateFromPemFile(certPemFile, keyPemFile);
        // SChannel geçici (ephemeral) anahtarla TLS sunucusu olamaz; PKCS#12 üzerinden anahtar kabına yükle.
        // Kalıcı değildir: sertifika Dispose edilince anahtar kabı silinir.
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null);
    }
}
