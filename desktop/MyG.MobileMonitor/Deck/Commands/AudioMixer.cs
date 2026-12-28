using System.Text.Json;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Deck.Commands;

/// <summary>
/// Uygulama bazlı ses. Aynı programın bütün çıkışlardaki oturumları tek satırdır. "Yalnız bunu duy" diğer programları susturur ve
/// sonunda önceki durumlarını geri verir; Windows susturmayı kalıcı tuttuğu için yapılan her değişiklik önce dosyaya yazılır.
/// </summary>
public sealed class AudioMixer(IAudioSessions sessions, string file, TimeProvider? time = null, Action<string>? log = null)
{
    /// <param name="Level">Ses göstergesi, 0-100.</param>
    /// <param name="Active">Şu an ses çıkarıyor (kısa duraklamalar sayılmaz).</param>
    /// <param name="Solo">"Yalnız bunu duy" bu uygulamada açık.</param>
    public sealed record App(string Id, string Name, int Volume, bool Muted, int Level = 0, bool Active = false, bool Solo = false);

    /// <summary>Geri verilecek susturma durumu.</summary>
    sealed record Saved(string Key, string StableId, string App, bool Muted);

    public const string SystemId = "system";
    const string Gone = "Bu uygulama artık ses kullanmıyor.";

    readonly object _gate = new();
    readonly MixerRows _rows = new(time ?? TimeProvider.System);
    readonly HashSet<string> _seen = new(StringComparer.Ordinal);                 // bu "yalnız" süresince bir kez ele alınan oturumlar
    readonly HashSet<string> _userSet = new(StringComparer.OrdinalIgnoreCase);    // kullanıcının bu sırada kendisi ayarladığı uygulamalar
    List<Saved>? _restore;
    string? _solo;
    object? _owner;
    bool _closed;

    public static string DefaultPath => Path.Combine(AppSettings.DataDir, "mixer-restore.json");

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <returns>Etkin ses çıkışı yoksa null.</returns>
    public IReadOnlyList<App>? List()
    {
        lock (_gate) return sessions.Update() is { } live ? _rows.Update(Follow(live), _solo) : null;
    }

    /// <summary>Kimse izlemiyor: sonraki listede eski satırlar görünmesin.</summary>
    public void ResetRows() { lock (_gate) _rows.Clear(); }

    public void SetVolume(string app, double percent)
    {
        double level = Math.Clamp(percent, 0, 100);
        lock (_gate)
        {
            Change(app, new(level / 100, level > 0 ? false : null));
            if (level > 0 && _solo is not null && !Same(app, _solo)) KeepUserChoice(app);
        }
    }

    public void ToggleMute(string app)
    {
        lock (_gate)
        {
            var own = (sessions.Update() ?? []).Where(s => Same(s.App, app)).ToList();
            Change(app, new(Muted: !(own.Count > 0 && own.All(s => s.Muted))));
            if (_solo is not null) KeepUserChoice(app);
        }
    }

    void Change(string app, SessionChange c)
    {
        var live = sessions.Update(s => Same(s.App, app) ? c : null);
        if (live is null || !live.Any(s => Same(s.App, app))) throw new InvalidOperationException(Gone);
    }

    // ---- Yalnız bunu duy ----

    /// <summary>Diğer uygulamaları susturur; aynı uygulama için yeniden çağrılırsa önceki durumları geri verir.</summary>
    /// <param name="owner">İsteyen bağlantı; kapanınca <see cref="Release(object)"/> eski durumu geri getirir.</param>
    public void ToggleSolo(string app, object? owner)
    {
        lock (_gate)
        {
            if (_closed) throw new InvalidOperationException("Program kapanıyor.");
            bool off = _solo is not null && Same(app, _solo);
            Release();
            if (off) return;
            if (sessions.Update() is not { } live || !live.Any(s => Same(s.App, app))) throw new InvalidOperationException(Gone);
            (_solo, _owner) = (app, owner);
            try { Enforce(live); }
            catch { Forget(); throw; }
        }
    }

    /// <summary>"Yalnız" sürerken yeni başlayan oturumları da kapsar.</summary>
    IReadOnlyList<MixerSession> Follow(IReadOnlyList<MixerSession> live)
    {
        if (_solo is null) return live;
        try { return Enforce(live); }
        catch (InvalidOperationException ex) { log?.Invoke($"Ses: {ex.Message}"); return live; }
    }

    /// <summary>Her oturum bir kez susturulur: kullanıcı sonradan açarsa yeniden susturulmaz.</summary>
    IReadOnlyList<MixerSession> Enforce(IReadOnlyList<MixerSession> live)
    {
        bool Wanted(MixerSession s) => !Same(s.App, _solo!);
        var fresh = live.Where(s => _seen.Add(s.Key) && !_userSet.Contains(s.App) && s.Muted != Wanted(s)).ToList();
        if (fresh.Count == 0) return live;
        var before = Restore;
        _restore = [.. before, .. fresh.Select(s => new Saved(s.Key, s.StableId, s.App, s.Muted))];
        if (!Save())
        {
            _restore = before;
            throw new InvalidOperationException("Ses kaydı yazılamadığı için uygulamalar susturulmadı.");
        }
        var keys = fresh.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        return sessions.Update(s => keys.Contains(s.Key) ? new(Muted: Wanted(s)) : null) ?? live;
    }

    void KeepUserChoice(string app)
    {
        _userSet.Add(app);
        if (Restore.RemoveAll(r => Same(r.App, app)) > 0) Save();
    }

    /// <summary>"Yalnız" açıksa kapatır ve önceki durumları geri verir.</summary>
    public void Release()
    {
        lock (_gate)
        {
            if (_solo is null) return;
            Forget();
            RestorePending();
        }
    }

    void Forget()
    {
        (_solo, _owner) = (null, null);
        _seen.Clear();
        _userSet.Clear();
    }

    /// <summary>Bağlantı kapandı: "yalnız"ı o açtıysa geri alınır.</summary>
    public void Release(object owner) { lock (_gate) if (ReferenceEquals(_owner, owner)) Release(); }

    /// <summary>Program kapanıyor: geri verir ve bir daha susturmaz.</summary>
    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            Release();
        }
    }

    /// <summary>Düzenli çağrılır: "yalnız" sürüyorsa yeni oturumları izler, bittiyse o sırada kapalı olan programların durumunu geri verir.</summary>
    public void Tick()
    {
        lock (_gate)
        {
            if (_solo is null) RestorePending();
            else if (sessions.Update() is { } live) Follow(live);
        }
    }

    void RestorePending()
    {
        if (Restore.Count == 0 || sessions.Update() is not { } live) return;
        var running = live.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        // Program yeniden açıldıysa oturumu yenidir; Windows susturmayı StableId ile hatırlamıştır
        bool Matches(Saved r, MixerSession s) => r.Key == s.Key || r.StableId == s.StableId && !running.Contains(r.Key);
        var done = new HashSet<Saved>();
        sessions.Update(s =>
        {
            var own = Restore.Where(r => Matches(r, s)).ToList();
            if (own.Count == 0) return null;
            done.UnionWith(own);
            return new(Muted: (own.FirstOrDefault(r => r.Key == s.Key) ?? own[0]).Muted);
        });
        if (done.Count == 0) return;
        Restore.RemoveAll(done.Contains);
        Save();
    }

    // ---- Dosya ----

    List<Saved> Restore => _restore ??= Load();

    List<Saved> Load()
    {
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<List<Saved>>(File.ReadAllText(file)) is { } l)
                return l.Where(r => r is { Key: not null, StableId: not null, App: not null }).ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { log?.Invoke($"Ses: uygulama kaydı okunamadı: {ex.Message}"); }
        return [];
    }

    bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(Restore));
            File.Move(file + ".tmp", file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log?.Invoke($"Ses: uygulama kaydı yazılamadı: {ex.Message}"); return false; }
    }
}

/// <summary>Karıştırıcı satırları: oturumları programa göre toplar, susan programı bir süre listede tutar, ses çıkaranı üste alır.</summary>
public sealed class MixerRows(TimeProvider time)
{
    /// <summary>Oturumu kapanan programın satırı bu kadar daha durur.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromSeconds(30);
    /// <summary>Cümle ya da parça arasındaki sessizlikte sıra oynamasın.</summary>
    public static readonly TimeSpan Linger = TimeSpan.FromSeconds(3);
    const double Audible = 0.001;

    sealed record Row(AudioMixer.App App, DateTimeOffset Seen, DateTimeOffset Heard);
    readonly Dictionary<string, Row> _rows = new(StringComparer.OrdinalIgnoreCase);

    public void Clear() => _rows.Clear();

    public IReadOnlyList<AudioMixer.App> Update(IReadOnlyList<MixerSession> live, string? solo)
    {
        var now = time.GetUtcNow();
        foreach (var g in live.GroupBy(s => s.App, StringComparer.OrdinalIgnoreCase))
        {
            // Satırdaki düzey, sesi duyulan oturumundur; hiçbiri çalmıyorsa varsayılan çıkıştaki
            var main = g.OrderByDescending(s => !s.Muted && s.Peak > Audible).ThenByDescending(s => s.OnDefault).First();
            bool muted = g.All(s => s.Muted);
            double peak = g.Where(s => !s.Muted).Select(s => s.Peak).DefaultIfEmpty().Max();
            var heard = peak > Audible ? now : _rows.TryGetValue(g.Key, out var old) ? old.Heard : DateTimeOffset.MinValue;
            _rows[g.Key] = new(new(main.App, main.Name, (int)Math.Round(main.Volume * 100), muted, (int)Math.Round(Math.Clamp(peak, 0, 1) * 100), !muted && now - heard < Linger), now, heard);
        }
        foreach (var (id, r) in _rows.ToList())
        {
            if (now - r.Seen >= Keep) _rows.Remove(id);
            else if (r.Seen != now) _rows[id] = r with { App = r.App with { Level = 0, Active = false } };
        }
        return _rows.Values.Select(r => r.App with { Solo = solo is not null && r.App.Id.Equals(solo, StringComparison.OrdinalIgnoreCase) })
            .OrderByDescending(a => a.Active).ThenBy(a => a.Id == AudioMixer.SystemId).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Id, StringComparer.Ordinal).ToList();
    }
}
