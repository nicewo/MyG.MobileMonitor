using System.Collections.ObjectModel;
using System.Windows;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor;

public enum EngineState { Stopped, Starting, Running, Stopping, Error }

/// <summary>Uygulamanın tek beyni: motor, API, cihaz listesi ve uyarılar.</summary>
public sealed class Controller
{
    public EngineHost Engine { get; } = new();
    public AppSettings Settings { get; } = AppSettings.Load();
    public ObservableCollection<PairedDevice> Devices { get; } = new();

    public EngineState State { get; private set; } = EngineState.Stopped;
    public string StatusText { get; private set; } = "Hazır";
    public string? Warning { get; private set; }
    public WarningAction WarningActionKind { get; private set; }

    public event Action? StateChanged;

    EngineApi? _api;
    CancellationTokenSource? _pollCts;
    QrPairingServer? _qr;
    UsbLink? _usb;

    public string UsbStatus => _usb?.Status ?? "";

    public string MachineName => Environment.MachineName;
    public string? LocalIp => EngineHost.GetLocalIp();

    public async Task InitializeAsync()
    {
        if (Engine.EngineExe is null)
        {
            SetWarning("Yayın motoru bulunamadı. Uygulama klasöründe 'engine\\sunshine.exe' olmalı.", WarningAction.None);
            Set(EngineState.Error, "Motor yok");
            return;
        }
        if (Settings.StartSharingOnLaunch) await StartAsync();
    }

    public Task ToggleAsync() => State == EngineState.Running ? StopAsync() : StartAsync();

    public async Task StartAsync()
    {
        if (State is EngineState.Running or EngineState.Starting) return;
        if (Engine.EngineExe is null) return;
        ClearWarning();

        // Kurulu Apollo aynı portları tutuyorsa çakışır
        if (EngineHost.IsApolloServiceRunning())
        {
            SetWarning("Apollo şu an çalışıyor ve aynı portları kullanıyor. Paylaşım için Apollo'yu durdurmak gerekiyor.", WarningAction.StopApollo);
            Set(EngineState.Stopped, "Apollo çalışıyor");
            return;
        }
        if (EngineHost.IsPortBusy())
        {
            SetWarning($"{EngineHost.BasePort}/{EngineHost.WebPort} portları başka bir program tarafından kullanılıyor (Sunshine/Apollo açık olabilir).", WarningAction.None);
            Set(EngineState.Stopped, "Port meşgul");
            return;
        }
        if (!EngineHost.IsVirtualDisplayDriverInstalled())
        {
            SetWarning("Sanal ekran sürücüsü (SudoVDA) kurulu değil. Tablet ek ekran olarak görünmez.",
                Engine.DriverInstallScript is null ? WarningAction.None : WarningAction.InstallDriver);
        }

        Set(EngineState.Starting, "Başlatılıyor…");
        try
        {
            await Task.Run(() =>
            {
                Engine.WriteConfig(Settings.IsUsbMode);
                Engine.EnsureFirewallRule();
            });

            var password = Settings.GetApiPassword();
            if (password is null)
            {
                password = Settings.CreateApiPassword();
                Settings.Save();
                await Engine.SetCredentialsAsync(Settings.ApiUser, password);
            }

            Engine.Start();
            _api?.Dispose();
            _api = new EngineApi(Settings.ApiUser, password);

            // Motor HTTP sunucusunu açana kadar bekle (en fazla ~20 sn)
            bool ok = false;
            for (int i = 0; i < 40 && Engine.IsRunning; i++)
            {
                try { if (await _api.LoginAsync()) { ok = true; break; } } catch { }
                await Task.Delay(500);
            }
            if (!ok)
            {
                // Şifre motorla uyuşmuyorsa (ör. veri klasörü silindi) yeniden ayarla ve bir kez daha dene
                if (Engine.IsRunning) await Engine.StopAsync(null);
                password = Settings.CreateApiPassword();
                Settings.Save();
                await Engine.SetCredentialsAsync(Settings.ApiUser, password);
                Engine.Start();
                _api.Dispose();
                _api = new EngineApi(Settings.ApiUser, password);
                for (int i = 0; i < 40 && Engine.IsRunning; i++)
                {
                    try { if (await _api.LoginAsync()) { ok = true; break; } } catch { }
                    await Task.Delay(500);
                }
            }
            if (!ok) throw new InvalidOperationException("Motor başlatılamadı. Ayrıntı için kayıt dosyasına bakın.");

            Set(EngineState.Running, "Paylaşım açık");
            await RefreshDevicesAsync();
            StartPolling();
            StartQrServer();
            if (Settings.IsUsbMode) StartUsb();
        }
        catch (Exception ex)
        {
            await Engine.StopAsync(null);
            SetWarning(ex.Message, WarningAction.OpenLog);
            Set(EngineState.Error, "Hata");
        }
    }

    public async Task StopAsync()
    {
        if (State is EngineState.Stopped or EngineState.Error && !Engine.IsRunning) return;
        Set(EngineState.Stopping, "Durduruluyor…");
        _pollCts?.Cancel();
        _qr?.Stop();
        _usb?.Stop();
        await Engine.StopAsync(_api);
        Ui(() => Devices.Clear());
        Set(EngineState.Stopped, "Paylaşım kapalı");
    }

    void StartPolling()
    {
        _pollCts?.Cancel();
        _pollCts = new CancellationTokenSource();
        var ct = _pollCts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(3000, ct).ContinueWith(_ => { });
                if (ct.IsCancellationRequested) break;
                if (!Engine.IsRunning)
                {
                    SetWarning("Yayın motoru beklenmedik şekilde kapandı.", WarningAction.OpenLog);
                    Set(EngineState.Error, "Motor kapandı");
                    Ui(() => Devices.Clear());
                    break;
                }
                try { await RefreshDevicesAsync(); } catch { }
            }
        }, ct);
    }

    public async Task RefreshDevicesAsync()
    {
        if (_api is null || State != EngineState.Running) return;
        var list = await _api.GetDevicesAsync();

        // Eşleşen her cihaz monitör olarak ayarlı olsun (girdi izni + sanal ekran)
        foreach (var d in list.Where(d => d.Perm != EngineApi.MonitorPerm || !d.AlwaysVirtualDisplay).ToList())
        {
            try { await _api.ConfigureAsMonitorAsync(d); } catch { }
        }

        Ui(() =>
        {
            Devices.Clear();
            foreach (var d in list) Devices.Add(d);
        });
    }

    public async Task<bool> PairAsync(string pin, string name)
    {
        if (_api is null || State != EngineState.Running) return false;
        if (string.IsNullOrWhiteSpace(name)) name = "Tablet";
        bool ok = await _api.PairAsync(pin.Trim(), name.Trim());
        if (ok)
        {
            // Tablet eşleşmeyi tamamlarken cihaz listeye düşer; birkaç kez yokla
            for (int i = 0; i < 5; i++) { await Task.Delay(800); await RefreshDevicesAsync(); }
        }
        return ok;
    }

    // ---- Bağlantı modu: Wi-Fi / USB kablo ----

    void StartUsb()
    {
        _usb ??= CreateUsb();
        _usb.Start();
    }

    UsbLink CreateUsb()
    {
        var u = new UsbLink(Settings, async deviceName =>
        {
            if (_api is null || State != EngineState.Running) throw new InvalidOperationException("Paylaşım kapalı");
            return await _api.RequestOtpAsync(deviceName);   // USB'de cihazın kendi modeliyle eşleşir
        });
        u.StatusChanged += () => StateChanged?.Invoke();
        return u;
    }

    /// <summary>Modu değiştirir; motor ayarları moda göre değiştiği için paylaşım açıksa yeniden başlatılır.</summary>
    public async Task SetConnectionModeAsync(bool usb)
    {
        var mode = usb ? "usb" : "wifi";
        if (Settings.ConnectionMode == mode) return;
        Settings.ConnectionMode = mode;
        Settings.Save();
        if (!usb) _usb?.Stop();
        if (State == EngineState.Running)
        {
            await StopAsync();
            await StartAsync();
        }
        StateChanged?.Invoke();
    }

    // ---- QR ile telefon ekleme ----

    void StartQrServer()
    {
        try
        {
            _qr ??= new QrPairingServer(async () =>
            {
                if (_api is null || State != EngineState.Running) throw new InvalidOperationException("Paylaşım kapalı");
                return await _api.RequestOtpAsync();
            });
            _qr.Start();
        }
        catch (Exception ex)
        {
            SetWarning($"QR sunucusu açılamadı (port {QrPairingServer.Port}): {ex.Message}", WarningAction.None);
        }
    }

    /// <summary>Telefonun okutacağı QR adresi (10 dk geçerli). Paylaşım kapalıysa ya da ağ yoksa null.</summary>
    public string? OpenQrSession()
    {
        if (State != EngineState.Running || LocalIp is not { } ip) return null;
        if (_qr is not { IsRunning: true }) StartQrServer();
        return _qr?.NewSession(ip);
    }

    public void CloseQrSession() => _qr?.EndSession();

    public async Task DisconnectAsync(PairedDevice d) { if (_api is not null) await _api.DisconnectAsync(d.Uuid); }

    /// <summary>Eşleşen cihazın adını değiştirir (monitör ayarları korunur).</summary>
    public async Task RenameAsync(PairedDevice d, string name)
    {
        if (_api is null || State != EngineState.Running) throw new InvalidOperationException("Paylaşım kapalıyken ad değiştirilemez.");
        await _api.ConfigureAsMonitorAsync(d, name);
        await RefreshDevicesAsync();
    }

    public async Task UnpairAsync(PairedDevice d)
    {
        if (_api is null) return;
        await _api.UnpairAsync(d.Uuid);
        await RefreshDevicesAsync();
    }

    public async Task RunWarningActionAsync()
    {
        switch (WarningActionKind)
        {
            case WarningAction.StopApollo:
                await Task.Run(EngineHost.StopApolloService);
                await Task.Delay(1500);
                ClearWarning();
                await StartAsync();
                break;
            case WarningAction.InstallDriver:
                var driverError = await Engine.InstallDriverAsync();
                ClearWarning();
                if (driverError is not null)
                    SetWarning(driverError, WarningAction.None);
                else if (!EngineHost.IsVirtualDisplayDriverInstalled())
                    SetWarning("Sürücü kurulumu tamamlanamadı. Ayrıntı: driver-install.log", WarningAction.OpenDriverLog);
                break;
            case WarningAction.OpenDriverLog:
                if (File.Exists(EngineHost.DriverLogFile))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{EngineHost.DriverLogFile}\"") { UseShellExecute = true });
                break;
            case WarningAction.OpenLog:
                if (File.Exists(EngineHost.LogFile))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{EngineHost.LogFile}\"") { UseShellExecute = true });
                break;
        }
    }

    void SetWarning(string text, WarningAction action) { Warning = text; WarningActionKind = action; StateChanged?.Invoke(); }
    void ClearWarning() { Warning = null; WarningActionKind = WarningAction.None; StateChanged?.Invoke(); }
    void Set(EngineState s, string text) { State = s; StatusText = text; StateChanged?.Invoke(); }
    static void Ui(Action a) => System.Windows.Application.Current?.Dispatcher.Invoke(a);
}

public enum WarningAction { None, StopApollo, InstallDriver, OpenLog, OpenDriverLog }
