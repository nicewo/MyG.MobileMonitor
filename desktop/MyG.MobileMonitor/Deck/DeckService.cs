using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MyG.MobileMonitor.Deck.Host;
using MyG.MobileMonitor.Deck.Telemetry;
using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Deck;

/// <summary>
/// Uygulama içindeki Deck yaşam döngüsü. Sunucu yalnız Monitör ya da Deck olarak kullanılan bir cihaz varken (Monitör cihazı mod eşitlemesi için bağlanır)
/// ya da şarj göstergesi açık ve eşleşmiş cihaz varken açıktır (<see cref="ShouldListen"/>)
/// ve yayın motorundan bağımsızdır: motorun sertifika ve eşleşme dosyalarını okur, motorun çalışmasını gerektirmez.
/// </summary>
public sealed class DeckService : IAsyncDisposable
{
    public const string FirewallRuleName = "MyG MobileMonitor Deck";

    static string StateFile => Path.Combine(AppSettings.DataDir, "sunshine_state.json");
    static string CertFile => Path.Combine(AppSettings.DataDir, "credentials", "cacert.pem");
    static string KeyFile => Path.Combine(AppSettings.DataDir, "credentials", "cakey.pem");
    public static string LogFile => Path.Combine(AppSettings.DataDir, "deck.log");

    readonly DeviceProfileStore _devices;
    readonly Func<string, DeviceMode, Task>? _changeMode;
    readonly Screens.ISessionControl? _session;
    readonly Audio.IDeckAudio? _audio;
    readonly Audio.ILoopbackCapture? _capture;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly object _logGate = new();
    DeckApiHost? _host;
    X509Certificate2? _cert;
    TelemetryCollector? _telemetry;
    Commands.ClipboardHistory? _clipboard;
    ForegroundApp? _foreground;

    public DeckProfileStore Profiles { get; } = new(DeckProfileStore.DefaultPath);
    public DeckShortcutStore Shortcuts { get; } = new(DeckShortcutStore.DefaultPath);
    public Commands.DeckOutputs Outputs { get; }
    /// <summary>Sunucudan uzun yaşar: susturulmuş kalan uygulamaları sunucu kapalıyken de geri açar.</summary>
    public Commands.AudioMixer Mixer { get; }
    public string Status { get; private set; } = "Deck kapalı";
    public bool HasClients => _host?.HasClients == true;
    public bool IsRunning => _host is not null;
    public IReadOnlyCollection<string> ConnectedDevices => _host?.ConnectedDevices ?? [];

    /// <summary>Sunucu durumu ya da bağlı cihazlar değişti.</summary>
    public event Action? Changed;

    /// <summary>Bağlı cihazın şarj raporu (cihaz kimliği, ölçüm). Yalnız <see cref="SetChargeReportsAsync"/> açıkken gelir.</summary>
    public event Action<string, Protocol.ChargeReport>? ChargeReported;
    public event Action<string>? ChargeLost;
    /// <summary>Cihazın arka plan şarj oturumu açıldı ya da kapandı.</summary>
    public event Action<string, bool>? ChargeBackgroundChanged;

    volatile bool _chargeReports;

    /// <summary>"Telefon şarj gücünü göster" ayarı. Bağlı cihazlara bildirilir; sunucu gerekiyorsa açılır, başka neden kalmadıysa kapanır.</summary>
    public Task SetChargeReportsAsync(bool wanted)
    {
        _chargeReports = wanted;
        return SyncAsync();
    }

    /// <summary>Sunucunun açık olma nedeni: kullanılan bir cihaz ya da şarj göstergesi açıkken eşleşmiş bir cihaz.</summary>
    public static bool ShouldListen(bool anyUsed, bool chargeReports, bool anyPaired) => anyUsed || (chargeReports && anyPaired);

    /// <param name="changeMode">Tabletten gelen mod isteğini uygular (cihaz kimliği, hedef mod).</param>
    /// <param name="session">Tabletten Genişlet / Yinele geçişi.</param>
    /// <param name="audio">PC sesinin Deck tabletine verilmesi; <paramref name="capture"/> ile birlikte verilir.</param>
    public DeckService(DeviceProfileStore devices, Func<string, DeviceMode, Task>? changeMode = null, Screens.ISessionControl? session = null,
        Audio.IDeckAudio? audio = null, Audio.ILoopbackCapture? capture = null)
    {
        (_audio, _capture) = (audio, capture);
        Outputs = new(new Audio.WindowsAudioDevices(), Commands.DeckOutputs.DefaultPath, audio);
        _session = session;
        _devices = devices;
        _changeMode = changeMode;
        Mixer = new(new Commands.WindowsAudioSessions(), Commands.AudioMixer.DefaultPath, log: Log);
    }

    /// <summary>Sunucuyu gerekliyse açar, değilse kapatır (<see cref="ShouldListen"/>). Mod, eşleşme ve şarj ayarı değişince çağrılır.</summary>
    public async Task SyncAsync()
    {
        await _gate.WaitAsync();
        try
        {
            // Kapanmadan önce bildirilir: arka plandaki uygulama aboneliğin bittiğini öğrenir, boşuna yeniden bağlanmaz
            if (_host is { } open) await open.SetChargeReportsAsync(_chargeReports);
            bool used = _devices.GetAll().Any(p => p.PreferredMode is DeviceMode.Deck or DeviceMode.Monitor);
            bool needed = ShouldListen(used, _chargeReports, new DeckDeviceAuthorizer(StateFile, _devices).AnyPaired());
            if (needed && _host is null) TryStart();
            else if (!needed && _host is not null)
            {
                await StopLockedAsync();
                Status = "Deck kapalı (kullanılan cihaz yok)";
            }
            else if (!needed) Status = "Deck kapalı (kullanılan cihaz yok)";
            // Panel açılmadan önce kopyalananlar da listede olsun; pano widget'ı ya da kullanılan cihaz yoksa pano hiç izlenmez
            if (used && Profiles.GetAll().Any(p => p.Content.Pages.Any(x => x.Widgets.Any(w => w.Type == DeckWidgetTypes.Clipboard)))) _clipboard?.EnsureStarted();
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    void TryStart()
    {
        if (!File.Exists(CertFile) || !File.Exists(KeyFile))
        {
            Status = "Deck bekliyor: paylaşımı bir kez başlatın (sertifika ilk açılışta oluşturulur)";
            return;
        }
        try
        {
            _cert = DeckServerCertificate.Load(CertFile, KeyFile);
            _telemetry = new TelemetryCollector(WindowsTelemetrySources.Create(Mixer, Outputs));   // yalnız abone varken örnekler
            _clipboard = new Commands.ClipboardHistory();
            var host = new DeckApiHost(new DeckHostOptions(), _cert, new DeckDeviceAuthorizer(StateFile, _devices), Profiles, log: Log, telemetry: _telemetry, commands: new Commands.DeckCommandExecutor(Shortcuts, _clipboard, Log, Mixer, Outputs), changeMode: _changeMode, session: _session, audio: _audio, capture: _capture);
            host.ConnectionsChanged += () => Changed?.Invoke();
            host.ChargeReported += (id, r) => ChargeReported?.Invoke(id, r);
            host.ChargeLost += id => ChargeLost?.Invoke(id);
            host.ChargeBackgroundChanged += (id, on) => ChargeBackgroundChanged?.Invoke(id, on);
            _ = host.SetChargeReportsAsync(_chargeReports);   // dinlemeden önce: ilk bağlanan da doğru durumu görür
            host.Start();
            _host = host;
            _foreground = new ForegroundApp();
            _foreground.Changed += host.SetForegroundApp;
            EnsureFirewallRule(host.Port);
            Status = $"Deck açık · port {host.Port} · yalnız yerel ağ";
            Log(Status);
        }
        catch (Exception ex) when (ex is SocketException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            _cert?.Dispose();
            _cert = null;
            _telemetry?.Dispose();
            _telemetry = null;
            _clipboard?.Dispose();
            _clipboard = null;
            _host = null;
            Status = $"Deck başlatılamadı: {ex.Message}";
            Log(Status);
        }
    }

    async Task StopLockedAsync()
    {
        _foreground?.Dispose();
        _foreground = null;
        if (_host is not null) await _host.DisposeAsync();
        _host = null;
        Mixer.Release();   // bağlantıların kapanması beklenmeden
        _cert?.Dispose();
        _cert = null;
        _telemetry?.Dispose();
        _telemetry = null;
        _clipboard?.Dispose();
        _clipboard = null;
    }

    /// <summary>Eşleşme kaldırıldı: cihazın şarj oturumu dahil tüm bağlantıları kapanır.</summary>
    public Task CloseDeviceAsync(string deviceId, string reason) => _host?.CloseDeviceAsync(deviceId, reason) ?? Task.CompletedTask;

    /// <summary>"Kullanılmıyor": panel ve mod oturumu kapanır, arka plan şarj oturumu açık kalır.</summary>
    public Task CloseSessionsAsync(string deviceId, string reason) => _host?.CloseSessionsAsync(deviceId, reason) ?? Task.CompletedTask;

    public string? AppVersionOf(string deviceId) => _host?.AppVersionOf(deviceId);
    public System.Net.IPAddress? LocalAddressOf(string deviceId) => _host?.LocalAddressOf(deviceId);
    public Task ClosePanelsAsync(string deviceId, string reason) => _host?.ClosePanelsAsync(deviceId, reason) ?? Task.CompletedTask;
    public Task NotifyModeChangingAsync(string deviceId, DeviceMode target) => _host?.NotifyModeChangingAsync(deviceId, target) ?? Task.CompletedTask;
    public Task NotifyModeAsync(string deviceId, DeviceMode mode) => _host?.NotifyModeAsync(deviceId, mode) ?? Task.CompletedTask;

    /// <summary>Yalnız özel ve etki alanı ağ profillerinde, yalnız bu program ve bu port için gelen bağlantı izni.</summary>
    static void EnsureFirewallRule(int port)
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return;
        var show = Run($"advfirewall firewall show rule name=\"{FirewallRuleName}\" verbose");
        if (show.Contains(port.ToString()) && show.Contains(exe, StringComparison.OrdinalIgnoreCase)) return;
        Run($"advfirewall firewall delete rule name=\"{FirewallRuleName}\"");
        Run($"advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow protocol=TCP localport={port} program=\"{exe}\" profile=private,domain enable=yes");
    }

    static string Run(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netsh.exe", args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            return o;
        }
        catch { return ""; }
    }

    /// <summary>Kısa olay kaydı (1 MB'ta döner). Sertifika, anahtar ya da mesaj içeriği yazılmaz.</summary>
    public void Log(string line)
    {
        lock (_logGate)
        {
            try
            {
                var f = new FileInfo(LogFile);
                if (f.Exists && f.Length > 1024 * 1024) File.Move(LogFile, LogFile + ".1", overwrite: true);
                File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
            catch (IOException) { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try { await StopLockedAsync(); }
        finally { _gate.Release(); }
    }
}
