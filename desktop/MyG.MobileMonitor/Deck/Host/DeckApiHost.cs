using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Deck.Telemetry;
using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Screens;

namespace MyG.MobileMonitor.Deck.Host;

public sealed record DeckHostOptions
{
    /// <summary>Motor portlarıyla (47984-48010) çakışmaz.</summary>
    public const int DefaultPort = 48020;
    public const string Path = "/deck/v1";
    /// <summary>Mod eşitleme oturumu; Monitör modundaki cihaz da bağlanır.</summary>
    public const string ModePath = "/mode/v1";
    /// <summary>Arka plan şarj oturumu; cihaz "kullanılıyor" sayılmaz.</summary>
    public const string ChargePath = "/charge/v1";
    /// <summary>PC sesi, yalnız PC'den tablete; cihaz "kullanılıyor" sayılmaz.</summary>
    public const string AudioPath = "/audio/v1";

    public IPAddress BindAddress { get; init; } = IPAddress.IPv6Any;
    public int Port { get; init; } = DefaultPort;
    /// <summary>Panel, mod ve ses oturumları için; şarj oturumları aynı sayıyla ama ayrı sınırlanır.</summary>
    public int MaxConnections { get; init; } = 16;
    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Bu süre içinde hiç mesaj (ping dahil) gelmezse bağlantı kapatılır. İstemci 30 sn'de bir ping gönderir.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(90);
    /// <summary>Yalnız yerel ağ adresleri (loopback, özel IPv4, link-local, IPv6 ULA). Kapatılamaz; testler loopback kullanır.</summary>
    public bool LanOnly => true;
}

/// <summary>
/// Yayın motorundan bağımsız Deck API sunucusu: TLS (karşılıklı sertifika) üzerinde WebSocket. Ek bağımlılık yoktur.
/// Sıra: LAN adresi → bağlantı sınırı → TLS el sıkışması (istemci sertifikası zorunlu) → kimlik/yetki (sertifika parmak izi +
/// Deck modu) → HTTP upgrade → <see cref="DeckConnection"/>. Yetkisiz bağlantı WebSocket'e yükseltilmeden 403 ile kapanır.
/// </summary>
public sealed class DeckApiHost : IAsyncDisposable
{
    readonly DeckHostOptions _opt;
    readonly X509Certificate2 _serverCert;
    readonly DeckDeviceAuthorizer _auth;
    readonly DeckProfileStore _profiles;
    readonly TimeProvider _time;
    readonly Action<string> _log;
    readonly TelemetryCollector? _telemetry;
    readonly Commands.IDeckCommandExecutor? _commands;
    readonly ConcurrentDictionary<DeckConnection, byte> _connections = new();
    readonly ConcurrentDictionary<ModeLinkConnection, byte> _links = new();
    readonly ConcurrentDictionary<AudioConnection, byte> _audios = new();
    readonly Audio.IDeckAudio? _audio;
    readonly Audio.ILoopbackCapture? _capture;
    /// <summary>Arka plan şarj oturumları, cihaz başına en çok bir. Değişiklikler ve bildirimleri <see cref="_chargeGate"/> içindedir.</summary>
    readonly ConcurrentDictionary<string, ModeLinkConnection> _charges = new();
    readonly object _chargeGate = new();
    readonly Func<string, DeviceMode, Task>? _changeMode;
    readonly ISessionControl? _session;
    readonly CancellationTokenSource _stop = new();
    TcpListener? _listener;
    Task? _acceptLoop;

    public DeckApiHost(DeckHostOptions options, X509Certificate2 serverCert, DeckDeviceAuthorizer auth, DeckProfileStore profiles,
        TimeProvider? time = null, Action<string>? log = null, TelemetryCollector? telemetry = null, Commands.IDeckCommandExecutor? commands = null, Func<string, DeviceMode, Task>? changeMode = null, ISessionControl? session = null,
        Audio.IDeckAudio? audio = null, Audio.ILoopbackCapture? capture = null)
    {
        if (audio is not null && capture is not null) (_audio, _capture) = (audio, capture);
        _changeMode = changeMode;
        _session = session;
        if (_session is not null) _session.StateChanged += OnSessionStateChanged;
        _commands = commands;
        if (_commands?.Clipboard is { } clip) clip.Changed += OnClipboardChanged;
        _telemetry = telemetry;
        if (_telemetry is not null) _telemetry.Sampled += OnSampled;
        _opt = options;
        _serverCert = serverCert;
        _auth = auth;
        _profiles = profiles;
        _time = time ?? TimeProvider.System;
        _log = log ?? (_ => { });
        _profiles.Changed += OnProfileChanged;
        _profiles.Deleted += OnProfileDeleted;
    }

    /// <summary>Bağlantı açıldı ya da kapandı.</summary>
    public event Action? ConnectionsChanged;

    /// <summary>Cihaz (kimliği sertifikadan) sınırları doğrulanmış bir şarj raporu gönderdi.</summary>
    public event Action<string, ChargeReport>? ChargeReported;
    /// <summary>Cihazın rapor verebilen son oturumu (mod ya da şarj) kapandı; şarj bilgisi artık geçerli değil.</summary>
    public event Action<string>? ChargeLost;
    /// <summary>Cihazın arka plan şarj oturumu açıldı (true) ya da kapandı (false).</summary>
    public event Action<string, bool>? ChargeBackgroundChanged;

    volatile bool _chargeWanted;
    long _linkOrder;

    /// <summary>Bağlı ve sonradan bağlanacak cihazlardan şarj raporu istenir ya da bırakılır.</summary>
    public Task SetChargeReportsAsync(bool wanted)
    {
        _chargeWanted = wanted;
        return Task.WhenAll(_links.Keys.Concat(_charges.Values).Select(l => l.SyncChargeAsync()));
    }

    public int Port => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? 0;
    /// <summary>Uygulaması açık en az bir tablet var (Deck paneli ya da bağlantı ekranı/yayın). Arka plan şarj ve ses oturumları sayılmaz.</summary>
    public bool HasClients => !_connections.IsEmpty || !_links.IsEmpty;
    public int ConnectionCount => _connections.Count;
    public IReadOnlyCollection<string> ConnectedDevices => _connections.Keys.Select(c => c.Principal.DeviceId).Distinct().ToList();

    public void Start()
    {
        if (_listener is not null) return;
        var l = new TcpListener(_opt.BindAddress, _opt.Port);
        if (_opt.BindAddress.AddressFamily == AddressFamily.InterNetworkV6) l.Server.DualMode = true;
        l.Start();
        _listener = l;
        _acceptLoop = Task.Run(AcceptLoopAsync);
        _log($"Deck sunucusu dinliyor: {_opt.BindAddress}:{Port}");
    }

    /// <summary>Cihazın tüm bağlantılarını kapatır (eşleşme kaldırıldı).</summary>
    public Task CloseDeviceAsync(string deviceId, string reason) => Task.WhenAll(CloseSessionsAsync(deviceId, reason),
        _charges.TryGetValue(deviceId, out var c) ? c.CloseAsync(WebSocketCloseStatus.PolicyViolation, reason) : Task.CompletedTask);

    /// <summary>Panelleri ve mod oturumunu kapatır ("Kullanılmıyor"); arka plan şarj oturumu açık kalır.</summary>
    public Task CloseSessionsAsync(string deviceId, string reason) => Task.WhenAll(ClosePanelsAsync(deviceId, reason),
        Task.WhenAll(LinksOf(deviceId).Select(l => l.CloseAsync(WebSocketCloseStatus.PolicyViolation, reason))),
        Task.WhenAll(_audios.Keys.Where(a => a.DeviceId == deviceId).Select(a => a.CloseAsync(reason))));

    IEnumerable<ModeLinkConnection> LinksOf(string deviceId) => _links.Keys.Where(l => l.DeviceId == deviceId);
    /// <summary>Açık mod oturumundaki tablet uygulamasının sürümü; bağlı değilse null.</summary>
    public string? AppVersionOf(string deviceId) => LinksOf(deviceId).Select(l => l.AppVersion).FirstOrDefault(v => v is not null);
    /// <summary>Cihazın en son açılan mod oturumunun PC tarafındaki adresi (kablo çekilince ölü oturum bir süre daha listede kalır).</summary>
    public IPAddress? LocalAddressOf(string deviceId) => LinksOf(deviceId).MaxBy(l => l.Order)?.LocalAddress;
    public Task NotifyModeChangingAsync(string deviceId, DeviceMode target) => Task.WhenAll(LinksOf(deviceId).Select(l => l.NotifyChangingAsync(target)));
    public Task NotifyModeAsync(string deviceId, DeviceMode mode) => Task.WhenAll(LinksOf(deviceId).Select(l => l.NotifyStateAsync(mode)));

    /// <summary>Yalnız açık Deck panellerini kapatır (mod ya da izin değişti); mod oturumu açık kalır.</summary>
    public Task ClosePanelsAsync(string deviceId, string reason) =>
        Task.WhenAll(_connections.Keys.Where(c => c.Principal.DeviceId == deviceId).Select(c => c.CloseAsync(WebSocketCloseStatus.PolicyViolation, reason)));

    bool PanelsFull => _connections.Count + _links.Count + _audios.Count >= _opt.MaxConnections;

    async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient tcp;
            try { tcp = await _listener!.AcceptTcpClientAsync(_stop.Token); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => HandleAsync(tcp));
        }
    }

    async Task HandleAsync(TcpClient tcp)
    {
        var remote = (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address;
        SslStream? ssl = null;
        bool handedOver = false;
        try
        {
            if (remote is null || !IsLanAddress(remote)) { _log($"Deck: yerel ağ dışı bağlantı reddedildi ({remote})."); return; }
            if (PanelsFull && _charges.Count >= _opt.MaxConnections) { _log("Deck: bağlantı sınırı dolu."); return; }
            tcp.NoDelay = true;

            using var hs = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            hs.CancelAfter(_opt.HandshakeTimeout);
            ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _serverCert,
                ClientCertificateRequired = true,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                // Kendinden imzalı istemci sertifikası beklenir; güven kararı aşağıda motorun eşleşme kaydıyla verilir
                RemoteCertificateValidationCallback = (_, cert, _, _) => cert is not null,
            }, hs.Token);

            var request = await ReadRequestHeadAsync(ssl, hs.Token);
            var path = request?.Split(' ', 3) is [_, var target, _] ? target : null;
            string reason;
            DeckPrincipal? principal = null;
            (string DeviceId, string Name, DeviceMode Mode)? link = null;
            (string DeviceId, string Name)? charge = null;
            if (path == DeckHostOptions.ChargePath) charge = _auth.AuthorizeCharge(ssl.RemoteCertificate, out reason);
            else if (path == DeckHostOptions.ModePath) link = _auth.AuthorizeModeLink(ssl.RemoteCertificate, out reason);
            else principal = _auth.Authorize(ssl.RemoteCertificate, out reason);
            if (path == DeckHostOptions.AudioPath && principal is not null && (_audio is null || !principal.CanControlPc))
                (principal, reason) = (null, "Cihazın PC'yi kontrol izni yok ya da ses sunulmuyor.");
            if (principal is null && link is null && charge is null)
            {
                _log($"Deck: bağlantı reddedildi ({remote}): {reason}");
                await WriteAsync(ssl, "HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n", hs.Token);
                return;
            }
            if (request is null || !TryGetUpgradeKey(request, out var key))
            {
                await WriteAsync(ssl, "HTTP/1.1 400 Bad Request\r\nConnection: close\r\nContent-Length: 0\r\n\r\n", hs.Token);
                return;
            }
            // Hangi sınırın geçerli olduğu yol okununca bellidir; eskisinin yerine geçen şarj oturumu yer kaplamaz
            if (charge is { } wanted ? _charges.Count >= _opt.MaxConnections && !_charges.ContainsKey(wanted.DeviceId) : PanelsFull)
            {
                _log("Deck: bağlantı sınırı dolu.");
                await WriteAsync(ssl, "HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\nContent-Length: 0\r\n\r\n", hs.Token);
                return;
            }
            await WriteAsync(ssl, "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                                  $"Sec-WebSocket-Accept: {AcceptKey(key)}\r\n\r\n", hs.Token);

            var options = new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(20) };
            if (path == DeckHostOptions.AudioPath)
            {
                (options.KeepAliveInterval, options.KeepAliveTimeout) = (TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));   // kopma sessizlikte de çabuk anlaşılsın
                tcp.SendBufferSize = 16 * 1024;   // yaklaşık 80 ms ses; büyük tampon gecikmeyi büyütür
            }
            var ws = WebSocket.CreateFromStream(ssl, options);
            if (charge is { } ch)
            {
                handedOver = true;
                await RunChargeAsync(ws, ssl.RemoteCertificate!, ch.DeviceId, ch.Name);
                return;
            }
            if (link is { } l)
            {
                var mode = new ModeLinkConnection(ws, ssl.RemoteCertificate!, _auth, l.DeviceId, l.Name, _changeMode, _time, _opt.IdleTimeout, _log, () => ConnectionsChanged?.Invoke(),
                    () => _chargeWanted, r => ChargeReported?.Invoke(l.DeviceId, r), session: _session, localAddress: (tcp.Client.LocalEndPoint as IPEndPoint)?.Address) { Order = Interlocked.Increment(ref _linkOrder) };
                _links[mode] = 0;
                handedOver = true;
                try { await mode.RunAsync(_stop.Token); }
                finally
                {
                    _links.TryRemove(mode, out _);
                    mode.Dispose();
                    NotifyIfChargeLost(l.DeviceId);
                }
                return;
            }
            if (path == DeckHostOptions.AudioPath)
            {
                var sound = new AudioConnection(ws, principal!.DeviceId, principal.DeviceName, _audio!, _capture!, _log);
                _audios[sound] = 0;
                handedOver = true;
                try { await sound.RunAsync(_stop.Token); }
                finally
                {
                    _audios.TryRemove(sound, out _);
                    sound.Dispose();
                }
                return;
            }
            var conn = new DeckConnection(ws, principal!, ssl.RemoteCertificate!, _auth, _profiles, _time, _opt.IdleTimeout, _log, _telemetry, _commands, _audio);
            _ = conn.NotifyForegroundAsync(_foreground);   // oturum açılınca profil yanıtından sonra gönderilir
            _connections[conn] = 0;
            handedOver = true;
            ConnectionsChanged?.Invoke();
            _log($"Deck: '{principal!.DeviceName}' bağlandı ({remote}).");
            try { await conn.RunAsync(_stop.Token); }
            finally
            {
                _connections.TryRemove(conn, out _);
                conn.Dispose();
                ConnectionsChanged?.Invoke();
                _log($"Deck: '{principal.DeviceName}' ayrıldı.");
            }
        }
        catch (Exception ex) when (ex is IOException or AuthenticationException or OperationCanceledException or SocketException or WebSocketException)
        {
            _log($"Deck: bağlantı kurulamadı ({remote}): {ex.GetType().Name}");
        }
        finally
        {
            if (!handedOver) ssl?.Dispose();
            tcp.Dispose();
        }
    }

    /// <summary>Arka plan şarj oturumu: <see cref="ConnectionsChanged"/> tetiklenmez, cihaz bağlı sayılmaz.</summary>
    async Task RunChargeAsync(WebSocket ws, X509Certificate cert, string deviceId, string name)
    {
        var conn = new ModeLinkConnection(ws, cert, _auth, deviceId, name, null, _time, _opt.IdleTimeout, _log,
            chargeWanted: () => _chargeWanted, onCharge: r => ChargeReported?.Invoke(deviceId, r), chargeOnly: true);
        ModeLinkConnection? old;
        lock (_chargeGate)
        {
            _charges.TryGetValue(deviceId, out old);
            _charges[deviceId] = conn;
            if (old is null) ChargeBackgroundChanged?.Invoke(deviceId, true);
        }
        if (old is not null) _ = old.CloseAsync(WebSocketCloseStatus.NormalClosure, "Yeni oturum açıldı");
        try { await conn.RunAsync(_stop.Token); }
        finally
        {
            lock (_chargeGate)
            {
                // Yerine yenisi geçtiyse kayıt artık onundur
                if (_charges.TryRemove(KeyValuePair.Create(deviceId, conn))) ChargeBackgroundChanged?.Invoke(deviceId, false);
            }
            conn.Dispose();
            NotifyIfChargeLost(deviceId);
        }
    }

    void NotifyIfChargeLost(string deviceId)
    {
        if (!LinksOf(deviceId).Any() && !_charges.ContainsKey(deviceId)) ChargeLost?.Invoke(deviceId);
    }

    /// <summary>İstek başı en çok 8 KB; başlıktan sonra fazladan bayt (erken WebSocket çerçevesi) kabul edilmez.</summary>
    static async Task<string?> ReadRequestHeadAsync(Stream s, CancellationToken ct)
    {
        var buf = new byte[8192];
        int n = 0;
        while (n < buf.Length)
        {
            int r = await s.ReadAsync(buf.AsMemory(n), ct);
            if (r == 0) return null;
            n += r;
            int end = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return end + 4 == n ? Encoding.ASCII.GetString(buf, 0, end) : null;
        }
        return null;
    }

    public static bool TryGetUpgradeKey(string head, out string key)
    {
        key = "";
        var lines = head.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3 || first[0] != "GET" || first[1] is not (DeckHostOptions.Path or DeckHostOptions.ModePath or DeckHostOptions.ChargePath or DeckHostOptions.AudioPath) || first[2] != "HTTP/1.1") return false;
        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int i = line.IndexOf(':');
            if (i > 0) h[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        if (!h.TryGetValue("Upgrade", out var up) || !up.Equals("websocket", StringComparison.OrdinalIgnoreCase)) return false;
        if (!h.TryGetValue("Connection", out var c) || !c.Contains("upgrade", StringComparison.OrdinalIgnoreCase)) return false;
        if (!h.TryGetValue("Sec-WebSocket-Version", out var v) || v != "13") return false;
        if (!h.TryGetValue("Sec-WebSocket-Key", out var k)) return false;
        try { if (Convert.FromBase64String(k).Length != 16) return false; } catch (FormatException) { return false; }
        key = k;
        return true;
    }

    public static string AcceptKey(string key) =>
        Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));

    static Task WriteAsync(Stream s, string text, CancellationToken ct) => s.WriteAsync(Encoding.ASCII.GetBytes(text), ct).AsTask();

    /// <summary>Loopback, özel IPv4 (10/8, 172.16/12, 192.168/16), link-local (169.254/16, fe80::/10), IPv6 ULA (fc00::/7).</summary>
    public static bool IsLanAddress(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return true;
        if (a.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }
        if (a.AddressFamily == AddressFamily.InterNetworkV6)
            return a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal;
        return false;
    }

    void OnProfileChanged(DeckProfile p)
    {
        foreach (var c in _connections.Keys) _ = c.NotifyProfileChangedAsync(p);
    }

    string? _foreground;

    /// <summary>PC'de öne gelen program; bağlı panellere sayfa bildirimi gider.</summary>
    public void SetForegroundApp(string? app)
    {
        _foreground = app;
        foreach (var c in _connections.Keys) _ = c.NotifyForegroundAsync(app);
    }

    void OnSessionStateChanged()
    {
        foreach (var l in _links.Keys) _ = l.SyncSessionAsync();
    }

    void OnClipboardChanged()
    {
        foreach (var c in _connections.Keys) _ = c.NotifyClipboardAsync();
    }

    void OnSampled(IReadOnlyList<MetricSample> samples)
    {
        foreach (var c in _connections.Keys) _ = c.OnSampledAsync(samples);
    }

    void OnProfileDeleted(string id)
    {
        var fallback = _profiles.Resolve(null);
        foreach (var c in _connections.Keys) _ = c.NotifyProfileDeletedAsync(id, fallback);
    }

    public async ValueTask DisposeAsync()
    {
        _profiles.Changed -= OnProfileChanged;
        _profiles.Deleted -= OnProfileDeleted;
        if (_session is not null) _session.StateChanged -= OnSessionStateChanged;
        if (_commands?.Clipboard is { } clip) clip.Changed -= OnClipboardChanged;
        if (_telemetry is not null) _telemetry.Sampled -= OnSampled;
        _stop.Cancel();
        _listener?.Stop();
        await Task.WhenAll(_connections.Keys.Select(c => c.CloseAsync(WebSocketCloseStatus.EndpointUnavailable, "Sunucu kapanıyor")));
        await Task.WhenAll(_links.Keys.Concat(_charges.Values).Select(l => l.CloseAsync(WebSocketCloseStatus.EndpointUnavailable, "Sunucu kapanıyor")));
        if (_acceptLoop is not null) await _acceptLoop;
        _stop.Dispose();
    }
}
