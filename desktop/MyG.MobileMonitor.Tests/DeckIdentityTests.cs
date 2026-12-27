using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using MyG.MobileMonitor.Deck.Host;
using MyG.MobileMonitor.Devices;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class DeckIdentityTests : IDisposable
{
    readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    static X509Certificate2 NewCert(string cn, out RSA key)
    {
        key = RSA.Create(2048);
        var req = new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
    }

    string State(params (string uuid, X509Certificate2 cert)[] devices)
    {
        var path = _dir.File("sunshine_state.json");
        var nodes = devices.Select(d => new { name = "T", cert = d.cert.ExportCertificatePem(), uuid = d.uuid, perm = 0 }).ToList<object>();
        nodes.Add(new { name = "bozuk", cert = "-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----", uuid = "X", perm = 0 });
        File.WriteAllText(path, JsonSerializer.Serialize(new { root = new { uniqueid = "pc", named_devices = nodes } }));
        return path;
    }

    [Fact]
    public void Engine_state_maps_certificate_fingerprint_to_device()
    {
        using var a = NewCert("a", out var ka);
        var map = PairedClientCertificates.Load(State(("A", a)));
        Assert.Equal("A", Assert.Single(map).Value);
        Assert.Equal(PairedClientCertificates.Fingerprint(a), map.Keys.Single());
        Assert.Empty(PairedClientCertificates.Load(_dir.File("yok.json")));
    }

    [Fact]
    public void Only_paired_deck_devices_are_authorized()
    {
        using var a = NewCert("a", out _);
        using var b = NewCert("b", out _);
        using var stranger = NewCert("x", out _);
        var store = new DeviceProfileStore(_dir.File("devices.json"));
        store.Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "Telefon", PreferredMode = DeviceMode.Deck, CanEditDeck = true });
        store.Upsert(new DeviceProfile { DeviceId = "B", DisplayName = "Tablet", PreferredMode = DeviceMode.Monitor });
        var state = State(("A", a), ("B", b));
        var auth = new DeckDeviceAuthorizer(state, store);

        var p = auth.Authorize(a, out _);
        Assert.Equal(new DeckPrincipal("A", "Telefon", true, null, PairedClientCertificates.Fingerprint(a)), p);
        Assert.Null(auth.Authorize(b, out var r1));                 // Monitör modunda
        Assert.Contains("Deck", r1);
        Assert.Null(auth.Authorize(stranger, out _));               // eşleşmemiş
        Assert.Null(auth.Authorize(null, out _));

        File.WriteAllText(state, """{"root":{"named_devices":[]}}""");   // eşleşme iptal edildi
        Assert.Null(auth.Authorize(a, out _));
    }

    [Fact]
    public void Charge_session_needs_only_the_pairing_not_a_mode()
    {
        using var a = NewCert("a", out _);
        using var noProfile = NewCert("n", out _);
        using var stranger = NewCert("x", out _);
        var store = new DeviceProfileStore(_dir.File("devices.json"));
        store.Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "Telefon", PreferredMode = DeviceMode.None });
        var state = State(("A", a), ("N", noProfile));
        var auth = new DeckDeviceAuthorizer(state, store);

        Assert.Equal(("A", "Telefon"), auth.AuthorizeCharge(a, out _));
        Assert.Null(auth.AuthorizeModeLink(a, out _));
        Assert.Null(auth.AuthorizeCharge(noProfile, out _));
        Assert.Null(auth.AuthorizeCharge(stranger, out _));
        Assert.Null(auth.AuthorizeCharge(null, out _));
        Assert.True(auth.AnyPaired());

        File.WriteAllText(state, """{"root":{"named_devices":[]}}""");   // profil kalsa da eşleşme yok
        Assert.Null(auth.AuthorizeCharge(a, out _));
        Assert.False(auth.AnyPaired());
    }

    [Theory]
    [InlineData(false, false, true, false)]     // ayar kapalı, kullanılan cihaz yok
    [InlineData(false, true, true, true)]       // yalnız şarj göstergesi için
    [InlineData(false, true, false, false)]     // eşleşmiş cihaz yok
    [InlineData(true, false, true, true)]       // ayar kapansa da cihaz kullanılıyor
    public void Server_listens_for_used_devices_or_charge_reports(bool used, bool charge, bool paired, bool listen) =>
        Assert.Equal(listen, MyG.MobileMonitor.Deck.DeckService.ShouldListen(used, charge, paired));

    [Fact]
    public void Server_certificate_loads_from_engine_pem_files_with_private_key()
    {
        using var c = NewCert("pc", out var key);
        File.WriteAllText(_dir.File("cacert.pem"), c.ExportCertificatePem());
        File.WriteAllText(_dir.File("cakey.pem"), key.ExportPkcs8PrivateKeyPem());
        using var loaded = DeckServerCertificate.Load(_dir.File("cacert.pem"), _dir.File("cakey.pem"));
        Assert.True(loaded.HasPrivateKey);
        Assert.Equal(c.Thumbprint, loaded.Thumbprint);
    }
}
