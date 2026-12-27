using MyG.MobileMonitor.Deck.Protocol;

namespace MyG.MobileMonitor.Screens;

/// <summary>Motorun yayınladığı ekran. <see cref="Session"/> boşsa sanal ekranlı oturum yoktur.</summary>
public sealed record EngineDisplay(string Session, string Selected, string Captured, int Sessions);

/// <summary>Ekran değişimi için motordan kullanılan işlemler.</summary>
public interface IDisplayEngine
{
    /// <returns>null: motor sürümü ekran değişimini desteklemiyor.</returns>
    Task<EngineDisplay?> GetDisplayAsync(CancellationToken ct = default);
    /// <summary>Yayını kesmeden yakalanan ekranı değiştirir; boş ad sanal ekrana döner. Motor reddederse <see cref="InvalidOperationException"/>.</summary>
    Task SelectDisplayAsync(string name, CancellationToken ct = default);
    Task<IReadOnlySet<string>> GetStreamingDevicesAsync(CancellationToken ct = default);
}

/// <summary>Mod oturumunun kullandığı yüz: cihaza gösterilecek durum ve değişiklik isteği.</summary>
public interface ISessionControl
{
    /// <summary>Durum değişmiş olabilir; aynı durum yeniden gönderilmez.</summary>
    event Action? StateChanged;
    SessionState StateFor(string deviceId, bool allowed);
    /// <summary>Hata mesajı kullanıcıya gösterilebilir (<see cref="InvalidOperationException"/>).</summary>
    Task SetAsync(string deviceId, SessionSet request);
}

/// <summary>
/// Genişlet / Yinele: Windows ekran düzenine ve sanal ekrana dokunmadan motorun yakaladığı ekranı değiştirir, pencereleri ve
/// imleci yanında taşır. Motor tek yakalama paylaştığı için ikinci bir yayın açıkken değişiklik reddedilir.
/// </summary>
public sealed class ScreenSwitchService(Func<IDisplayEngine?> engine, IDesktop desktop, TimeProvider? time = null, Action<string>? log = null) : ISessionControl
{
    /// <summary>Motorun yeni ekranı açması için beklenen süre (tablet 5 sn içinde yanıt bekler).</summary>
    public TimeSpan SwitchTimeout { get; init; } = TimeSpan.FromSeconds(3);

    readonly MirrorHold _hold = new(time ?? TimeProvider.System);
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly List<MovedWindow> _moved = new();
    volatile EngineDisplay? _display;
    volatile IReadOnlySet<string> _streaming = new HashSet<string>();

    public event Action? StateChanged;
    /// <summary>Genişlet ile Yinele arasında geçildi.</summary>
    public event Action? Switched;

    public bool IsMirrored => _hold.Active;
    public bool IsMirroredFor(string deviceId) => _hold.Active && _hold.Owner == deviceId;
    /// <summary>PC'deki kartta düğmeler gösterilsin mi.</summary>
    public bool IsAvailableFor(string deviceId) => _display is { Session.Length: > 0 } && (_streaming.Contains(deviceId) || IsMirroredFor(deviceId));

    public SessionState StateFor(string deviceId, bool allowed)
    {
        var d = _display;
        var screens = desktop.GetScreens();
        // Ekran listesi yalnız değiştirebilecek cihaza gösterilir
        var list = allowed ? Candidates(screens, d).Select((s, i) => new SessionScreen(s.Id, $"Ekran {i + 1} ({s.Bounds.Width}×{s.Bounds.Height})", s.Primary)).ToList() : [];
        bool can = allowed && list.Count > 0 && IsAvailableFor(deviceId) && d!.Sessions <= 1;
        return new(_hold.Active ? SessionDisplay.Mirror : SessionDisplay.Extend, _hold.Screen, list, can);
    }

    /// <summary>Yinelenebilecek ekranlar: sanal ekran dışındakiler, önce Windows ana ekranı.</summary>
    static IEnumerable<ScreenArea> Candidates(IEnumerable<ScreenArea> screens, EngineDisplay? d) =>
        screens.Where(s => s.Id != d?.Session).OrderByDescending(s => s.Primary).ThenBy(s => s.Id, StringComparer.Ordinal);

    public async Task SetAsync(string deviceId, SessionSet request)
    {
        await _gate.WaitAsync();
        try
        {
            var e = engine() ?? throw new InvalidOperationException("PC'de paylaşım kapalı.");
            var d = await RefreshAsync(e) ?? throw new InvalidOperationException("Yayın motoru ekran değişimini desteklemiyor; PC uygulamasını güncelleyin.");
            if (d.Session.Length == 0) throw new InvalidOperationException("Açık bir ek ekran yayını yok.");
            if (d.Sessions > 1) throw new InvalidOperationException("Aynı anda ikinci bir tablet yayın alıyor; ekran değiştirilemez.");
            if (!_streaming.Contains(deviceId) && !IsMirroredFor(deviceId)) throw new InvalidOperationException("Bu cihaz şu an yayın almıyor.");
            if (request.Display == SessionDisplay.Extend) await ExtendAsync(e, d);
            else await MirrorAsync(e, d, deviceId, request.Screen);
        }
        finally { _gate.Release(); }
        Switched?.Invoke();
        StateChanged?.Invoke();
    }

    async Task MirrorAsync(IDisplayEngine e, EngineDisplay d, string deviceId, string? screenId)
    {
        var screens = desktop.GetScreens();
        var candidates = Candidates(screens, d).ToList();
        // Ana ekran sanal ekransa (kullanıcı Windows'ta öyle ayarladıysa) ilk fiziksel ekran
        var target = (screenId is null ? candidates.FirstOrDefault() : candidates.FirstOrDefault(s => s.Id == screenId))
            ?? throw new InvalidOperationException(screenId is null ? "Yinelenecek başka ekran yok." : "Seçilen ekran bağlı değil.");
        if (_hold.Screen == target.Id && d.Selected == target.Id) { _hold.Begin(deviceId, target.Id); return; }

        await e.SelectDisplayAsync(target.Id);
        if (!await WaitCapturedAsync(e, target.Id))
        {
            // Motor bu ekranı açamadı ya da ekran kartı kodlayıcıya uymuyor: önceki seçime dön
            await e.SelectDisplayAsync(_hold.Screen ?? "");
            throw new InvalidOperationException("Bu ekran yayınlanamadı. Ekran başka bir ekran kartına bağlı olabilir.");
        }
        _hold.Begin(deviceId, target.Id);
        if (screens.FirstOrDefault(s => s.Id == d.Session) is { } from)
            _moved.AddRange(await Task.Run(() => desktop.MoveWindows(from, target)));
        log?.Invoke($"Ekran: yinele ({target.Id}).");
    }

    async Task<bool> WaitCapturedAsync(IDisplayEngine e, string name)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var d = await e.GetDisplayAsync();
            if (d is null || d.Selected != name) return false;   // motor seçimi bıraktı
            if (d.Captured == name) { _display = d; return true; }
            if (clock.Elapsed >= SwitchTimeout) return false;
            await Task.Delay(100);
        }
    }

    async Task ExtendAsync(IDisplayEngine e, EngineDisplay d)
    {
        // Oturum bittiyse ya da motor ekranı bıraktıysa seçim zaten silinmiştir
        if (d.Session.Length > 0 && d.Selected.Length > 0) await e.SelectDisplayAsync("");
        if (_moved.Count > 0 && desktop.GetScreens().FirstOrDefault(s => s.Id == d.Session) is { } to)
        {
            var windows = _moved.ToList();
            await Task.Run(() => desktop.RestoreWindows(windows, to));
        }
        Forget();
        log?.Invoke("Ekran: genişlet.");
    }

    /// <summary>Düzenli yoklama (birkaç saniyede bir): kopma süresini işletir, bağlı cihazlara güncel durumu bildirir.</summary>
    public async Task TickAsync()
    {
        if (engine() is not { } e || !await _gate.WaitAsync(0)) return;   // değişiklik sürüyor
        bool ended = false;
        try
        {
            if (await RefreshAsync(e) is { } d && _hold.Active)
            {
                var seen = new MirrorObservation(d.Session.Length > 0, d.Selected == _hold.Screen, desktop.GetScreens().Any(s => s.Id == _hold.Screen), _streaming);
                if (_hold.ShouldEnd(seen))
                {
                    await ExtendAsync(e, d);
                    ended = true;
                }
            }
        }
        finally { _gate.Release(); }
        if (ended) Switched?.Invoke();
        StateChanged?.Invoke();
    }

    /// <summary>Cihazın yayını PC'den bilerek bitirildi (bağlantı kesildi, mod değişti): beklemeden Genişlet'e dönülür.</summary>
    public async Task EndAsync(string deviceId)
    {
        if (!IsMirroredFor(deviceId) || engine() is not { } e) return;
        await _gate.WaitAsync();
        try
        {
            if (IsMirroredFor(deviceId) && await RefreshAsync(e) is { } d) await ExtendAsync(e, d);
        }
        finally { _gate.Release(); }
        Switched?.Invoke();
        StateChanged?.Invoke();
    }

    /// <summary>Motor kapandı: sanal ekran ve seçim de yok; pencereleri Windows ana ekranda bırakır.</summary>
    public async Task ResetAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Forget();
            _display = null;
            _streaming = new HashSet<string>();
        }
        finally { _gate.Release(); }
        StateChanged?.Invoke();
    }

    void Forget()
    {
        _hold.End();
        _moved.Clear();
    }

    async Task<EngineDisplay?> RefreshAsync(IDisplayEngine e)
    {
        var d = await e.GetDisplayAsync();
        _streaming = d is null ? new HashSet<string>() : await e.GetStreamingDevicesAsync();
        return _display = d;
    }
}
