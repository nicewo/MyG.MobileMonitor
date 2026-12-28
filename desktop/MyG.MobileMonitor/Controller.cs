using System.Collections.ObjectModel;
using System.Windows;
using MyG.MobileMonitor.Audio;
using MyG.MobileMonitor.Deck;
using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Screens;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor;

public enum EngineState { Stopped, Starting, Running, Stopping, Error }

/// <summary>Uygulamanın tek beyni: motor, API, cihaz listesi ve uyarılar.</summary>
public sealed class Controller
{
    public EngineHost Engine { get; } = new();
    public AppSettings Settings { get; } = AppSettings.Load();
    public ObservableCollection<DeviceEntry> Devices { get; } = new();

    /// <summary>Keşfedilen (USB'de görülen, eşleşmemiş ya da otomatik bağlanmayan) cihazlar. Eşleşmiş listeden ayrıdır.</summary>
    public ObservableCollection<DiscoveredDevice> Discovered { get; } = new();
    readonly DiscoveryRegistry _discovery = new();

    /// <summary>Eşleşmiş cihaz envanteri + kalıcı cihaz profilleri (devices.json).</summary>
    public DeviceInventory Inventory { get; } = new(new DeviceProfileStore(DeviceProfileStore.DefaultPath));

    /// <summary>Motordan bağımsız Deck sunucusu ve Deck profilleri.</summary>
    public DeckService Deck { get; }

    /// <summary>Yayın sürerken Genişlet / Yinele geçişi.</summary>
    readonly ScreenSwitchService _screens;

    /// <summary>Sesin yönü: PC, tablet ya da ikisi (yayında ve Deck'te).</summary>
    readonly AudioSwitchService _audio;
    readonly WindowsAudioDevices _audioDevices = new();
    readonly System.Threading.Timer _audioRetry;

    public Controller()
    {
        _screens = new ScreenSwitchService(() => State == EngineState.Running ? _api : null, new DesktopScreens(s => Deck?.Log(s)), log: s => Deck?.Log(s));
        _screens.Switched += () => _ = RefreshDevicesAsync();
        _audio = new AudioSwitchService(() => State == EngineState.Running ? _api : null, SpeakerSilencer.CreateDefault(_audioDevices, s => Deck?.Log(s)),
            () => FindTabletAudioDevice() is not null, log: s => Deck?.Log(s));
        Deck = new DeckService(Inventory.Store, ChangeModeFromDeviceAsync, new SessionControl(_screens, _audio, AddNetwork),
            _audio, new LoopbackCapture(_audioDevices, () => FindTabletAudioDevice()?.Id));
        Deck.Changed += () => { _ = RefreshDevicesAsync(); StateChanged?.Invoke(); };
        // Susturulan aygıt o an takılı değilse (çekilen kulaklık) geri takılınca açılır
        _audioRetry = new(_ => { RestorePendingAudio(); _ = TickDeckAudioAsync(); }, null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
        AppDomain.CurrentDomain.UnhandledException += (_, _) => RestoreAudio();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RestoreAudio();
    }

    /// <summary>Deck tabletinin dinlediği ses motor kapalıyken de izlenir; motor yoklaması zaten sürüyorsa bu çağrı boşa düşer.</summary>
    async Task TickDeckAudioAsync()
    {
        if (!_audio.NeedsTick) return;
        try { await _audio.TickAsync(); }
        catch (Exception ex) { Deck.Log($"Ses: {ex.Message}"); }
    }

    void RestorePendingAudio()
    {
        try { _audio.RestorePending(); }
        catch (Exception ex) { Deck.Log($"Ses geri açılamadı: {ex.Message}"); }
        try { Deck.Mixer.Tick(); }
        catch (Exception ex) { Deck.Log($"Uygulama sesleri geri açılamadı: {ex.Message}"); }
    }

    /// <summary>Program kapanıyor: PC hoparlörünü ve susturulan uygulamaları hemen geri açar, bir daha susturmaz.</summary>
    public void RestoreAudio()
    {
        try { _audio.Shutdown(); }
        catch (Exception ex) { Deck.Log($"Ses geri açılamadı: {ex.Message}"); }   // aygıt dosyada kayıtlı; sonraki açılışta düzelir
        try { Deck.Mixer.Close(); }
        catch (Exception ex) { Deck.Log($"Uygulama sesleri geri açılamadı: {ex.Message}"); }
    }

    // ---- Tablet ses cihazı ----

    /// <summary>"Tablet ses cihazı" olarak seçilebilecek sanal çıkışlar.</summary>
    public IReadOnlyList<AudioOutput> TabletAudioDevices() => _audioDevices.GetOutputs().Where(o => o.IsVirtual).ToList();

    AudioOutput? FindTabletAudioDevice() =>
        Settings.TabletAudioDevice.Length == 0 ? null : _audioDevices.GetOutputs().FirstOrDefault(o => o.Id == Settings.TabletAudioDevice);

    /// <summary>Yakalanacak ses aygıtını değiştirir; motor ayarı olduğu için paylaşım açıksa yeniden başlatılır.</summary>
    public async Task SetTabletAudioDeviceAsync(string id)
    {
        if (Settings.TabletAudioDevice == id) return;
        Settings.TabletAudioDevice = id;
        Settings.Save();
        if (State != EngineState.Running) return;
        await StopAsync();
        await StartAsync();
    }

    // PC'de kullanıcının başlattığı eşleştirme pencereleri (PIN / QR / USB onayı)
    readonly PairingConsentTracker _pairingConsent = new();
    static readonly TimeSpan PinPairingWindow = TimeSpan.FromMinutes(2);
    static readonly TimeSpan QrPairingWindow = TimeSpan.FromMinutes(10);   // QR oturumu süresiyle aynı
    static readonly TimeSpan UsbPairingWindow = TimeSpan.FromMinutes(5);
    volatile IReadOnlyList<string> _lastKnownIds = [];

    // Onaylanan USB cihazını profile bağlamak için bekleyen seri numarası
    readonly object _usbLinkGate = new();
    (string Serial, HashSet<string> ConnectedBefore, DateTimeOffset Expires)? _pendingUsbLink;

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

    /// <summary>
    /// Güncelleme kimseyi bölmeden kurulabilir mi: yayın yok, uygulaması açık tablet yok. Deck'i hep açık tutan sabit
    /// tablet için gece (03-06) yalnız Deck bağlıyken de kurulur; tablet birkaç saniyede kendisi yeniden bağlanır.
    /// </summary>
    public bool CanUpdateQuietly(DateTime now) => !_screens.IsMirrored && !_audio.DeckActive && CanUpdateQuietly(_lastEntries.Any(e => e.Device.Connected), Deck.HasClients, now.Hour is >= 3 and < 6);
    public static bool CanUpdateQuietly(bool streaming, bool tabletOpen, bool night) => !streaming && (!tabletOpen || night);

    /// <param name="resumeSharing">Sessiz güncellemeden önce paylaşım açıktı; ayar kapalı olsa da yeniden başlat.</param>
    public async Task InitializeAsync(bool resumeSharing = false)
    {
        await Task.Run(RestorePendingAudio);   // önceki çalışma çökmeyle bittiyse susturulmuş aygıt burada açılır
        if (Inventory.Store.LoadWarning is { } profileWarning) SetWarning(profileWarning, WarningAction.None);
        else if (Deck.Profiles.LoadWarning is { } deckWarning) SetWarning(deckWarning, WarningAction.None);
        await Deck.SyncAsync();   // Deck motor kapalıyken de çalışır
        if (Engine.EngineExe is null)
        {
            SetWarning("Yayın motoru bulunamadı. Uygulama klasöründe 'engine\\sunshine.exe' olmalı.", WarningAction.None);
            Set(EngineState.Error, "Motor yok");
            return;
        }
        if (Settings.StartSharingOnLaunch || resumeSharing) await StartAsync();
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
                Engine.WriteConfig(Settings.IsUsbMode, Settings.TabletAudioDevice);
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
            if (!Deck.IsRunning) _ = Deck.SyncAsync();   // ilk açılışta sertifika motorla oluşur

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
        await _audio.ResetAsync();   // PC sesi, motorun kapanması beklenmeden geri gelir
        await Engine.StopAsync(_api);
        await _screens.ResetAsync();
        Ui(() => { Devices.Clear(); Discovered.Clear(); });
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
                    await _audio.ResetAsync();
                    Ui(() => Devices.Clear());
                    await _screens.ResetAsync();
                    break;
                }
                try { await _audio.TickAsync(); } catch (Exception ex) { Deck.Log($"Ses: {ex.Message}"); }
                try { await _screens.TickAsync(); } catch { }
                try { await CompleteUserInitiatedPairingsAsync(); } catch { }
                try { await RefreshDevicesAsync(); } catch { }
                try { LinkPendingUsbDevice(); } catch { }
            }
        }, ct);
    }

    /// <summary>
    /// Salt okunur liste yenileme: motordaki cihaz izinleri, sanal ekran, eşleşme veya oturum durumu
    /// burada asla değiştirilmez. (Önceki sürüm her yenilemede tüm cihazları monitör yapıyordu.)
    /// </summary>
    public async Task RefreshDevicesAsync()
    {
        if (_api is not { } api || State != EngineState.Running) return;
        var entries = (await Inventory.ReadAsync(api)).Select(WithDeckState).Select(WithTransport).Select(WithAppVersion).Select(WithScreenState).ToList();
        _lastKnownIds = entries.Select(e => e.Uuid).ToList();
        Ui(() =>
        {
            Devices.Clear();
            foreach (var e in entries) Devices.Add(e);
        });
        _lastEntries = entries;
        UpdateDiscovered();   // profil/eşleşme değiştiyse keşif listesindeki durumlar da değişir
    }

    /// <summary>Tablet kablo çekilince hangi adrese geçeceğini ve oradaki bit hızı tavanını bilir. Yoklamada değişiklik varsa yeniden gönderilir.</summary>
    SessionState AddNetwork(SessionState s) => s with
    {
        Addresses = LocalAddresses.Current(),
        WifiMaxKbps = Settings.IsUsbMode ? EngineHost.WifiMaxKbps : null,
    };

    /// <summary>Bağlı monitörün bağlantı türü: USB ya da Wi-Fi. Mod oturumu yoksa (eski uygulama) yazılmaz.</summary>
    DeviceEntry WithTransport(DeviceEntry e) =>
        e.Mode == DeviceMode.Monitor && e.Device.Connected && Deck.LocalAddressOf(e.Uuid) is { } local
            ? e with { StatusText = $"{e.StatusText} · {(LocalAddresses.IsOnUsb(local) ? "USB" : "Wi-Fi")}" }
            : e;

    /// <summary>Bağlı tabletteki uygulama bu PC'deki APK'dan eskiyse kartta yazar (tablet de aynı anda güncellemeyi önerir).</summary>
    DeviceEntry WithAppVersion(DeviceEntry e) =>
        Deck.AppVersionOf(e.Uuid) is { } v && QrPairingServer.ApkVersion is { } apk && IsOlder(v, apk.name)
            ? e with { StatusText = $"{e.StatusText} · tablet uygulaması eski (v{v}, yenisi v{apk.name})" }
            : e;

    public static bool IsOlder(string current, string available) =>
        Version.TryParse(current, out var c) && Version.TryParse(available, out var a) && c < a;

    DeviceEntry WithScreenState(DeviceEntry e) => e.Mode != DeviceMode.Monitor || !_screens.IsAvailableFor(e.Uuid) ? e
        : e with { CanSwitchScreen = true, IsMirrored = _screens.IsMirrored };

    /// <summary>Cihaz kartındaki Genişlet / Yinele. Yayın kesilmez; Yinele Windows ana ekranını gösterir.</summary>
    public Task SetScreenAsync(DeviceEntry e, bool mirror) =>
        _screens.SetAsync(e.Uuid, new SessionSet(mirror ? SessionDisplay.Mirror : SessionDisplay.Extend));

    /// <summary>Deck cihazının durumu motordan değil Deck sunucusundan gelir.</summary>
    DeviceEntry WithDeckState(DeviceEntry e)
    {
        if (e.Mode != DeviceMode.Deck) return e;
        if (Deck.ConnectedDevices.Contains(e.Uuid)) return e with { State = DeviceLifecycleState.ActiveDeck, StatusText = "Deck olarak bağlı" };
        return Deck.IsRunning ? e : e with { StatusText = $"{e.StatusText} · {Deck.Status}" };
    }

    /// <summary>Ayar/mod değişikliğinden sonra: cihaz Deck'teyse ya da Deck'ten çıktıysa oturumunu kapat, sunucuyu gerekirse aç/kapat.</summary>
    async Task AfterDeviceChangeAsync(string uuid, DeviceMode before)
    {
        var now = Inventory.Store.Get(uuid)?.PreferredMode ?? DeviceMode.None;
        if (now != DeviceMode.Monitor)
        {
            try { await _audio.EndAsync(uuid); } catch { }   // olmazsa yoklama yeniden dener
            try { await _screens.EndAsync(uuid); } catch { }
        }
        if (now != DeviceMode.Deck || Inventory.Store.Get(uuid)?.CanControlPc != true)
        {
            try { await _audio.LeaveDeckAsync(uuid, toMonitor: now == DeviceMode.Monitor); }
            catch (Exception ex) { Deck.Log($"Ses: {ex.Message}"); }
        }
        if (Inventory.Store.Get(uuid) is null) await Deck.CloseDeviceAsync(uuid, "Eşleşme kaldırıldı");
        else if (now == DeviceMode.None) await Deck.CloseSessionsAsync(uuid, "Cihaz artık kullanılmıyor");
        else
        {
            if (before == DeviceMode.Deck) await Deck.ClosePanelsAsync(uuid, "Cihaz ayarları değişti");
            await Deck.NotifyModeAsync(uuid, now);   // tablet açıksa kendiliğinden bu moda geçer
        }
        await Deck.SyncAsync();
    }

    /// <summary>Politika kararı: USB'de görülen seri numarası hangi profile bağlı, otomatik başlatılabilir mi.</summary>
    UsbDecision DecideUsb(string serial) => DevicePolicyService.EvaluateUsb(serial, _lastEntries);

    UsbDecision DecideForDiscovery(string serial)
    {
        var d = DecideUsb(serial);
        return d.Trust == UsbTrust.KnownAuto && _usb?.IsHeld(serial) == true
            ? d with { Trust = UsbTrust.KnownManual, CanConnect = true, Reason = "bağlantı koptu" }
            : d;
    }

    void UpdateDiscovered()
    {
        var list = _discovery.Update(_usb is { IsRunning: true } u ? u.Scan : [], DecideForDiscovery);
        Ui(() =>
        {
            if (Discovered.SequenceEqual(list)) return;   // her taramada butonlar yeniden oluşmasın
            Discovered.Clear();
            foreach (var d in list) Discovered.Add(d);
        });
    }

    /// <summary>Manuel yenileme: eşleşmiş liste motordan, keşif listesi USB'den hemen yeniden okunur.</summary>
    public async Task RefreshNowAsync()
    {
        _usb?.Refresh();
        await RefreshDevicesAsync();
    }

    IReadOnlyList<DeviceEntry> _lastEntries = [];

    /// <summary>Onaylanan USB cihazı zaten eşleşmişse, onaydan sonra bağlanan cihazı o seri numarasına bağlar.</summary>
    void LinkPendingUsbDevice()
    {
        lock (_usbLinkGate)
        {
            if (_pendingUsbLink is not { } p) return;
            if (DateTimeOffset.UtcNow > p.Expires) { _pendingUsbLink = null; return; }
            if (DeviceInventory.PickUsbLinkCandidate(_lastEntries, p.ConnectedBefore) is { } id && Inventory.LinkUsbSerial(p.Serial, id))
                _pendingUsbLink = null;
        }
    }

    /// <summary>Kullanıcının PC'de başlattığı eşleştirme sonucu yeni beliren cihazları Monitör olarak kurar.</summary>
    async Task CompleteUserInitiatedPairingsAsync()
    {
        if (_api is not { } api || State != EngineState.Running) return;
        var paired = await Inventory.CompleteUserInitiatedPairingsAsync(api, _pairingConsent);
        if (!Deck.IsRunning && paired.Any(r => r.Error is null)) await Deck.SyncAsync();   // ilk eşleşen cihaz: sunucu artık gerekli
        foreach (var r in paired)
        {
            if (r.Error is not null)
            {
                SetWarning($"'{r.Device.Name}' eşleşti ama monitör olarak ayarlanamadı: {r.Error}", WarningAction.None);
                continue;
            }
            lock (_usbLinkGate)
            {
                // USB onayıyla yeni eşleşen cihaz: seri numarasını bu profile bağla
                if (_pendingUsbLink is { } p && Inventory.LinkUsbSerial(p.Serial, r.Device.Uuid)) _pendingUsbLink = null;
            }
        }
    }

    /// <summary>Kullanıcının açık isteğiyle eşleşmiş bir cihazı Monitör olarak kurar.</summary>
    public async Task SetupAsMonitorAsync(PairedDevice d)
    {
        if (_api is not { } api || State != EngineState.Running) throw new InvalidOperationException("Paylaşım kapalıyken cihaz kurulamaz.");
        await Inventory.SetupAsMonitorAsync(api, d, DeviceProfileOrigin.UserSetup);
        await AfterDeviceChangeAsync(d.Uuid, DeviceMode.None);
        await RefreshDevicesAsync();
    }

    async Task BeginPairingWindowAsync(TimeSpan duration)
    {
        // Başlangıç listesini motordan taze al: pencere öncesi cihazlar asla "yeni" sayılmaz
        var ids = _api is { } api ? (await api.GetDevicesAsync()).Select(d => d.Uuid) : _lastKnownIds;
        _pairingConsent.Begin(ids, duration);
    }

    public async Task<bool> PairAsync(string pin, string name)
    {
        if (_api is null || State != EngineState.Running) return false;
        if (string.IsNullOrWhiteSpace(name)) name = "Tablet";
        await BeginPairingWindowAsync(PinPairingWindow);
        bool ok = await _api.PairAsync(pin.Trim(), name.Trim());
        if (ok)
        {
            // Tablet eşleşmeyi tamamlarken cihaz listeye düşer; birkaç kez yokla
            for (int i = 0; i < 5; i++)
            {
                await Task.Delay(800);
                await CompleteUserInitiatedPairingsAsync();
                await RefreshDevicesAsync();
            }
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
        var u = new UsbLink(Settings, DecideUsb, async (serial, deviceName) =>
        {
            if (_api is null || State != EngineState.Running) throw new InvalidOperationException("Paylaşım kapalı");
            await BeginPairingWindowAsync(UsbPairingWindow);   // yalnızca kullanıcı USB cihazını onayladıktan sonra çağrılır
            lock (_usbLinkGate)
                _pendingUsbLink = (serial, _lastEntries.Where(e => e.Device.Connected).Select(e => e.Uuid).ToHashSet(StringComparer.Ordinal),
                    DateTimeOffset.UtcNow + UsbPairingWindow);
            return await _api.RequestOtpAsync(deviceName);   // USB'de cihazın kendi modeliyle eşleşir
        }, serial => _lastEntries.Any(e => e.Device.Connected && e.Profile?.UsbSerial == serial));
        u.StatusChanged += () => StateChanged?.Invoke();
        u.ScanChanged += UpdateDiscovered;
        return u;
    }

    /// <summary>
    /// Keşif listesindeki cihaz için kullanıcı onayı: eşleşmemişse uygulama kurulumu + USB ağı + eşleştirme,
    /// eşleşmiş ama otomatik başlamayan cihazsa yalnızca bağlantı başlatılır.
    /// </summary>
    public void ConnectDiscovered(DiscoveredDevice d)
    {
        if (!d.HasAction || _usb is null) return;
        _usb.Approve(d.Serial);
        StateChanged?.Invoke();
    }

    /// <summary>Cihaz detay panelindeki tercihleri kaydeder (gerekirse motorda monitör izinlerini kurar).</summary>
    public async Task ApplyDeviceSettingsAsync(DeviceEntry e, DeviceSettings s, bool unlinkUsb)
    {
        if (_api is not { } api || State != EngineState.Running) throw new InvalidOperationException("Paylaşım kapalıyken cihaz ayarları değiştirilemez.");
        await WithModeSyncAsync(e.Uuid, s.Mode, () => Inventory.ApplySettingsAsync(api, e.Device, s, unlinkUsb));
    }

    /// <summary>Cihaz kartındaki Monitör/Deck seçimini uygular.</summary>
    public async Task ChangeDeviceModeAsync(DeviceEntry e, DeviceMode mode)
    {
        if (_api is not { } api || State != EngineState.Running) throw new InvalidOperationException("Paylaşım kapalıyken kullanım modu değiştirilemez.");
        await WithModeSyncAsync(e.Uuid, mode, () => Inventory.ChangeModeAsync(api, e.Device, mode));
    }

    readonly SemaphoreSlim _modeGate = new(1, 1);

    /// <summary>
    /// Modu değiştirir ve tablete bildirir. Önce "değişiyor" gider (tablet yayını hata göstermeden kapatır), sonra gerçek
    /// durum; değişiklik başarısız olursa tablet eski modda kaldığını öğrenir. PC ve tablet aynı anda isterse sırayla işlenir.
    /// </summary>
    async Task WithModeSyncAsync(string uuid, DeviceMode target, Func<Task> change)
    {
        await _modeGate.WaitAsync();
        try
        {
            var before = Inventory.Store.Get(uuid)?.PreferredMode ?? DeviceMode.None;
            if (before != target) await Deck.NotifyModeChangingAsync(uuid, target);
            try { await change(); }
            catch { await Deck.NotifyModeAsync(uuid, before); throw; }
            await AfterDeviceChangeAsync(uuid, before);
        }
        finally { _modeGate.Release(); }
        await RefreshDevicesAsync();
        _usb?.Poke();
    }

    /// <summary>Tablette seçilen mod: PC'deki kart da kendiliğinden değişir.</summary>
    Task ChangeModeFromDeviceAsync(string uuid, DeviceMode mode) =>
        _lastEntries.FirstOrDefault(e => e.Uuid == uuid) is { } entry
            ? ChangeDeviceModeAsync(entry, mode)
            : throw new InvalidOperationException("PC'de paylaşım kapalı ya da cihaz listesi henüz hazır değil.");

    /// <summary>
    /// USB hata ayıklama ile otomatik kurulumu açar/kapatır. Açıkken adb ile uygulama kurulur ve USB ağı açılır;
    /// kapalıyken adb hiç çalıştırılmaz ve keşif listesi USB cihazı göstermez.
    /// </summary>
    public void SetUsbDebugSetup(bool on)
    {
        if (Settings.UsbDebugSetup == on) return;
        Settings.UsbDebugSetup = on;
        Settings.Save();
        if (_usb is { IsRunning: true } u) { u.Stop(); u.Start(); }
        UpdateDiscovered();
        StateChanged?.Invoke();
    }

    public bool UsbAdbActive => _usb is { IsRunning: true, AdbMode: true };

    /// <summary>Modu değiştirir; motor ayarları moda göre değiştiği için paylaşım açıksa yeniden başlatılır.</summary>
    public async Task SetConnectionModeAsync(bool usb)
    {
        var mode = usb ? "usb" : "wifi";
        if (Settings.ConnectionMode == mode) return;
        Settings.ConnectionMode = mode;
        Settings.Save();
        if (!usb) { _usb?.Stop(); UpdateDiscovered(); }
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
        var url = _qr?.NewSession(ip);
        if (url is not null) _pairingConsent.Begin(_lastKnownIds, QrPairingWindow);
        return url;
    }

    public void CloseQrSession() => _qr?.EndSession();

    public async Task DisconnectAsync(PairedDevice d)
    {
        if (_api is null) return;
        await _api.DisconnectAsync(d.Uuid);
        await _audio.EndAsync(d.Uuid);     // bilerek kesildi: ses ve ekran seçimi saklanmaz
        await _screens.EndAsync(d.Uuid);
    }

    /// <summary>Eşleşen cihazın yalnızca adını değiştirir; motordaki izinler ve mod ayarları korunur.</summary>
    public async Task RenameAsync(PairedDevice d, string name)
    {
        if (_api is null || State != EngineState.Running) throw new InvalidOperationException("Paylaşım kapalıyken ad değiştirilemez.");
        await Inventory.RenameAsync(_api, d, name);
        await RefreshDevicesAsync();
    }

    /// <summary>Eşleşmeyi iptal eder (motordaki sertifika kaydı silinir) ve cihaz profilini kaldırır.</summary>
    public async Task UnpairAsync(PairedDevice d)
    {
        if (_api is null) return;
        await Inventory.UnpairAsync(_api, d);
        await AfterDeviceChangeAsync(d.Uuid, DeviceMode.Deck);   // sertifika silindi; açık Deck oturumu da kapanır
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
