using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using MyG.MobileMonitor.Screens;

namespace MyG.MobileMonitor.Services;

/// <summary>Motorun eşleşmiş cihaz kaydı (named_certs). Uuid eşleştirmede atanır ve istemci sertifikasına bağlıdır.</summary>
public sealed record PairedDevice(string Uuid, string Name, uint Perm, bool AlwaysVirtualDisplay)
{
    public string DisplayMode { get; init; } = "";
    public bool EnableLegacyOrdering { get; init; } = true;
    public bool AllowClientCommands { get; init; } = true;
    /// <summary>Motorun aktif RTSP oturumlarından hesapladığı gerçek bağlantı durumu.</summary>
    public bool Connected { get; init; }
    public JsonArray? DoCommands { get; init; }
    public JsonArray? UndoCommands { get; init; }

    /// <summary>Monitör kullanımı için gereken izinler ve her bağlantıda sanal ekran açık mı.</summary>
    public bool IsMonitorConfigured => (Perm & EngineApi.MonitorPerm) == EngineApi.MonitorPerm && AlwaysVirtualDisplay;
}

/// <summary>Motorun yerel (sadece bu PC) HTTPS API'si.</summary>
public sealed class EngineApi : IEngineClient, IDisplayEngine, IDisposable
{
    /// <summary>Monitör kullanımı için cihaz izinleri: dokunma, kalem, fare, klavye, pano, listeleme/görüntüleme/başlatma.</summary>
    public const uint MonitorPerm =
        (1u << 9) | (1u << 10) | (1u << 11) | (1u << 12) |   // touch, pen, mouse, keyboard
        (1u << 16) | (1u << 17) |                             // clipboard set/read
        (1u << 24) | (1u << 25) | (1u << 26);                 // list, view, launch

    readonly HttpClient _http;
    readonly string _user, _password;
    bool _loggedIn;

    public EngineApi(string user, string password)
    {
        _user = user; _password = password;
        var handler = new SocketsHttpHandler
        {
            CookieContainer = new CookieContainer(),
            UseCookies = true,
            SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true }, // kendinden imzalı, sadece localhost
        };
        _http = new HttpClient(handler)
        {
            BaseAddress = new Uri($"https://localhost:{EngineHost.WebPort}/"),
            Timeout = TimeSpan.FromSeconds(8),
        };
    }

    static StringContent Json(object body) =>
        new(System.Text.Json.JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    public async Task<bool> LoginAsync(CancellationToken ct = default)
    {
        var resp = await _http.PostAsync("api/login", Json(new { username = _user, password = _password }), ct);
        _loggedIn = resp.IsSuccessStatusCode;
        return _loggedIn;
    }

    async Task<JsonNode?> CallAsync(HttpMethod method, string path, object? body = null, CancellationToken ct = default)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!_loggedIn && !await LoginAsync(ct))
                throw new InvalidOperationException("Motora giriş yapılamadı.");

            using var req = new HttpRequestMessage(method, path);
            req.Content = Json(body ?? new { });
            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.Unauthorized) { _loggedIn = false; continue; }
            resp.EnsureSuccessStatusCode();
            var text = await resp.Content.ReadAsStringAsync(ct);
            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        }
        throw new InvalidOperationException("Motor yetkilendirmesi başarısız.");
    }

    public async Task<List<PairedDevice>> GetDevicesAsync(CancellationToken ct = default)
    {
        var node = await CallAsync(HttpMethod.Get, "api/clients/list", null, ct);
        var list = new List<PairedDevice>();
        if (node?["named_certs"] is JsonArray arr)
        {
            foreach (var c in arr)
            {
                if (c is null) continue;
                list.Add(new PairedDevice(
                    c["uuid"]?.GetValue<string>() ?? "",
                    c["name"]?.GetValue<string>() ?? "Cihaz",
                    c["perm"]?.GetValue<uint>() ?? 0,
                    c["always_use_virtual_display"]?.GetValue<bool>() ?? false)
                {
                    DisplayMode = c["display_mode"]?.GetValue<string>() ?? "",
                    EnableLegacyOrdering = c["enable_legacy_ordering"]?.GetValue<bool>() ?? true,
                    AllowClientCommands = c["allow_client_commands"]?.GetValue<bool>() ?? true,
                    Connected = c["connected"]?.GetValue<bool>() ?? false,
                    DoCommands = c["do"]?.DeepClone() as JsonArray,
                    UndoCommands = c["undo"]?.DeepClone() as JsonArray,
                });
            }
        }
        return list;
    }

    /// <summary>Tabletin ekranında görünen PIN'i gönderir. Başarılıysa true.</summary>
    public async Task<bool> PairAsync(string pin, string name, CancellationToken ct = default)
    {
        var node = await CallAsync(HttpMethod.Post, "api/pin", new { pin, name }, ct);
        return node?["status"]?.GetValue<bool>() ?? false;
    }

    /// <summary>Cihazı monitör olarak ayarlar: tam girdi izni + her bağlantıda sanal ekran.</summary>
    public Task ConfigureAsMonitorAsync(PairedDevice d, string? newName = null, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "api/clients/update", new
        {
            uuid = d.Uuid,
            name = string.IsNullOrWhiteSpace(newName) ? d.Name : newName.Trim(),
            display_mode = "",
            perm = MonitorPerm,
            enable_legacy_ordering = true,
            allow_client_commands = false,
            always_use_virtual_display = true,
            @do = Commands(d.DoCommands),      // kullanıcının do/undo komutları korunur
            undo = Commands(d.UndoCommands),
        }, ct);

    /// <summary>Yalnızca adı değiştirir; izin, sanal ekran, görüntü modu ve komutlar olduğu gibi gönderilir.</summary>
    public Task RenameAsync(PairedDevice d, string newName, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "api/clients/update", new
        {
            uuid = d.Uuid,
            name = newName.Trim(),
            display_mode = d.DisplayMode,
            perm = d.Perm,
            enable_legacy_ordering = d.EnableLegacyOrdering,
            allow_client_commands = d.AllowClientCommands,
            always_use_virtual_display = d.AlwaysVirtualDisplay,
            @do = Commands(d.DoCommands),
            undo = Commands(d.UndoCommands),
        }, ct);

    /// <summary>"Kullanılmıyor": eşleşme kalır, izin 0 ve sanal ekran kapalı; ad, görüntü modu ve komutlar korunur.</summary>
    public Task RevokeAccessAsync(PairedDevice d, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "api/clients/update", new
        {
            uuid = d.Uuid,
            name = d.Name,
            display_mode = d.DisplayMode,
            perm = 0u,
            enable_legacy_ordering = d.EnableLegacyOrdering,
            allow_client_commands = false,
            always_use_virtual_display = false,
            @do = Commands(d.DoCommands),
            undo = Commands(d.UndoCommands),
        }, ct);

    static JsonNode Commands(JsonArray? source) => source?.DeepClone() ?? new JsonArray();

    /// <summary>
    /// QR ile PIN'siz eşleştirme: motordan 3 dakika geçerli tek kullanımlık OTP ister.
    /// Telefon mygmm://IP:PORT?pin=OTP&amp;passphrase=... bağlantısıyla gelince PIN sorulmadan eşleşir.
    /// </summary>
    public async Task<(string otp, string passphrase)> RequestOtpAsync(string deviceName = "", CancellationToken ct = default)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        var passphrase = System.Security.Cryptography.RandomNumberGenerator.GetString(chars, 8);
        var node = await CallAsync(HttpMethod.Post, "api/otp", new { passphrase, deviceName }, ct);
        var otp = node?["otp"]?.GetValue<string>();
        if (string.IsNullOrEmpty(otp)) throw new InvalidOperationException(node?["message"]?.ToString() ?? "OTP alınamadı");
        return (otp, passphrase);
    }

    // ---- Yayınlanan ekran ----

    public async Task<EngineDisplay?> GetDisplayAsync(CancellationToken ct = default)
    {
        try
        {
            var n = await CallAsync(HttpMethod.Get, "api/display", null, ct);
            return n is null ? null : new EngineDisplay(n["session"]?.GetValue<string>() ?? "", n["selected"]?.GetValue<string>() ?? "",
                n["captured"]?.GetValue<string>() ?? "", n["sessions"]?.GetValue<int>() ?? 0);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { return null; }   // eski motor
    }

    public async Task SelectDisplayAsync(string name, CancellationToken ct = default)
    {
        try { await CallAsync(HttpMethod.Post, "api/display", new { name }, ct); }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            throw new InvalidOperationException("Ekran şu an değiştirilemiyor: yayın bitmiş ya da ikinci bir tablet yayın alıyor.", ex);
        }
    }

    public async Task<IReadOnlySet<string>> GetStreamingDevicesAsync(CancellationToken ct = default) =>
        (await GetDevicesAsync(ct)).Where(d => d.Connected).Select(d => d.Uuid).ToHashSet(StringComparer.Ordinal);

    public Task DisconnectAsync(string uuid, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "api/clients/disconnect", new { uuid }, ct);

    public Task UnpairAsync(string uuid, CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "api/clients/unpair", new { uuid }, ct);

    public Task QuitAsync(CancellationToken ct = default) =>
        CallAsync(HttpMethod.Post, "api/quit", null, ct);

    public void Dispose() => _http.Dispose();
}
