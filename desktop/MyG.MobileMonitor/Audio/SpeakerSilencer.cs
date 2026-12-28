using System.Text.Json;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Audio;

public enum SilenceResult
{
    Silent,
    /// <summary>Kullanıcı susturmayı kendisi kaldırdı; yeniden susturulmaz.</summary>
    UserUnmuted,
    /// <summary>Bu aygıtta susturunca yakalama da susuyor ya da bu ölçülemedi.</summary>
    Unsupported,
}

/// <summary>
/// PC hoparlörünü tablet dinlerken susturur ve geri açar. Sessiz bir sanal aygıt varsa varsayılan çıkış ona alınır, yoksa varsayılan
/// çıkış susturulur. Yalnız kendi yaptığını geri alır; ses düzeyine hiç dokunmaz.
/// <para>Her değişiklik yapılmadan ÖNCE dosyaya yazılır: çökmeden sonraki açılışta ya da çekilmiş kulaklık geri takılınca
/// <see cref="RestorePending"/> düzeltir.</para>
/// </summary>
public sealed class SpeakerSilencer(IAudioDevices devices, string file, Action<string>? log = null)
{
    const int MaxProbes = 3;

    /// <summary>Geri alınacak iş. <see cref="Virtual"/> null: Device susturuldu; değilse varsayılan çıkış Device'tan Virtual'a alındı.</summary>
    sealed record Change(string Device, string? Virtual);

    sealed class Saved
    {
        public List<Change> Restore { get; set; } = new();
        /// <summary>Susturulunca da yakalanabildiği bu PC'de ölçülmüş aygıtlar.</summary>
        public List<string> CapturedWhileMuted { get; set; } = new();
    }

    readonly object _gate = new();
    readonly HashSet<string> _silentLoopback = new();
    readonly Dictionary<(string Id, bool Muted), int> _probes = new();
    Saved? _saved;
    string? _heldDevice;    // tablet dinlerken susturulan aygıt
    Change? _heldChange;    // null: aygıtı zaten kullanıcı susturmuştu, geri açılmaz
    bool _closed;

    public static SpeakerSilencer CreateDefault(IAudioDevices? devices = null, Action<string>? log = null) =>
        new(devices ?? new WindowsAudioDevices(), Path.Combine(AppSettings.DataDir, "audio-restore.json"), log);

    /// <summary>Varsayılan çıkış susturulup tablete ses verilebilir mi. Aygıt ilk kez görülüyorsa ölçer (ses en çok yarım saniye kesilir).</summary>
    public bool CanSilence()
    {
        lock (_gate)
        {
            if (_closed || devices.GetDefaultId() is not { } id) return false;
            return _heldDevice is not null || devices.GetOutputs().Any(o => o.IsSilent) || IsCapturedWhileMuted(id);
        }
    }

    /// <summary><see cref="CanSilence"/>'ın bilinen sonucu; ölçüm yapmaz, sesi kesmez. null: bu aygıt daha ölçülmedi.</summary>
    public bool? KnownToSilence()
    {
        lock (_gate)
        {
            if (_closed || devices.GetDefaultId() is not { } id) return false;
            if (_heldDevice is not null || State.CapturedWhileMuted.Contains(id) || devices.GetOutputs().Any(o => o.IsSilent)) return true;
            return _silentLoopback.Contains(id) || _probes.Any(p => p.Key.Id == id && p.Value >= MaxProbes) ? false : null;
        }
    }

    /// <summary>Varsayılan çıkışı susturur; tablet dinlediği sürece düzenli çağrılır ve değişen aygıtı izler.</summary>
    public SilenceResult Enforce()
    {
        lock (_gate)
        {
            if (_closed) return SilenceResult.Unsupported;
            RestorePending();
            var id = devices.GetDefaultId();
            if (_heldDevice is not null && id is not null)
            {
                if (_heldChange?.Virtual is { } v)
                {
                    if (id == v) return SilenceResult.Silent;
                }
                else if (id == _heldDevice)
                {
                    if (devices.GetMuted(id) != false) return SilenceResult.Silent;
                    if (_heldChange is { } c) Remove(c);
                    (_heldDevice, _heldChange) = (null, null);
                    return SilenceResult.UserUnmuted;
                }
            }
            Release();   // çıkış değişti: eskisi geri açılır
            return id is null ? SilenceResult.Silent : Engage(id);
        }
    }

    SilenceResult Engage(string id)
    {
        var outputs = devices.GetOutputs();
        if (outputs.Any(o => o.Id == id && o.IsSilent)) return SilenceResult.Silent;   // kullanıcı zaten sessiz aygıtı seçmiş
        if (outputs.FirstOrDefault(o => o.IsSilent) is { } sink)
        {
            var move = Add(new(id, sink.Id));
            if (devices.MoveDefault(id, sink.Id))
            {
                (_heldDevice, _heldChange) = (id, move);
                log?.Invoke($"Ses: varsayılan çıkış '{sink.Name}' yapıldı.");
                return SilenceResult.Silent;
            }
            TryRestore(move);
        }
        if (!IsCapturedWhileMuted(id) || devices.GetMuted(id) is not { } muted) return SilenceResult.Unsupported;
        if (muted) { (_heldDevice, _heldChange) = (id, null); return SilenceResult.Silent; }

        var change = Add(new(id, null));
        if (!devices.SetMuted(id, true)) { TryRestore(change); return SilenceResult.Unsupported; }
        (_heldDevice, _heldChange) = (id, change);
        log?.Invoke("Ses: PC hoparlörü susturuldu.");
        return SilenceResult.Silent;
    }

    /// <summary>PC sesini geri verir. Kullanıcının kendi susturduğu aygıt susturulmuş kalır.</summary>
    public void Release()
    {
        lock (_gate)
        {
            var change = _heldChange;
            (_heldDevice, _heldChange) = (null, null);
            if (change is null) return;
            bool done = TryRestore(change);   // log yoksa da çalışmalı: argümanın içine yazma
            log?.Invoke(done ?"Ses: PC hoparlörü geri açıldı." : "Ses: susturulan aygıt bağlı değil; takılınca geri açılacak.");
        }
    }

    /// <summary>Program kapanıyor: geri açar ve bundan sonraki susturma isteklerini reddeder.</summary>
    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            Release();
        }
    }

    /// <summary>Çökmeden ya da takılı olmayan aygıttan kalan işleri geri alır.</summary>
    public void RestorePending()
    {
        lock (_gate)
        {
            foreach (var c in State.Restore.Where(c => !ReferenceEquals(c, _heldChange)).ToList())
                if (TryRestore(c)) log?.Invoke("Ses: susturulmuş kalan aygıt geri açıldı.");
        }
    }

    bool TryRestore(Change c)
    {
        bool done;
        if (c.Virtual is null) done = devices.SetMuted(c.Device, false);
        else
        {
            var outputs = devices.GetOutputs();
            var target = outputs.FirstOrDefault(o => o.Id == c.Device) ?? outputs.FirstOrDefault(o => !o.IsVirtual);
            done = target is not null && devices.MoveDefault(c.Virtual, target.Id);
        }
        if (done) Remove(c);
        return done;
    }

    // ---- Susturulunca yakalama sürüyor mu ----

    bool IsCapturedWhileMuted(string id)
    {
        if (State.CapturedWhileMuted.Contains(id)) return true;
        if (_silentLoopback.Contains(id) || devices.GetMuted(id) is not { } muted) return false;
        int tries = _probes.GetValueOrDefault((id, muted));
        if (tries >= MaxProbes) return false;
        _probes[(id, muted)] = tries + 1;

        // Önce ölçümün kendisi sınanır: ton duyulmuyorsa sonuç çıkarılamaz
        if (devices.HearsTone(id) != true) { log?.Invoke("Ses: yakalama ölçülemedi; 'tablet' seçeneği gösterilmiyor."); return false; }
        bool? heard = true;   // kullanıcı zaten susturmuşsa ton susturulmuş halde duyuldu
        if (!muted)
        {
            var change = Add(new(id, null));
            try { heard = devices.SetMuted(id, true) ? devices.HearsTone(id) : null; }
            finally { TryRestore(change); }
        }
        if (heard == false) _silentLoopback.Add(id);
        if (heard == true) { State.CapturedWhileMuted.Add(id); Save(); }
        log?.Invoke(heard switch
        {
            true => "Ses: hoparlör susturulunca yakalama sürüyor.",
            false => "Ses: hoparlör susturulunca yakalama da susuyor; 'tablet' seçeneği gösterilmiyor.",
            _ => "Ses: yakalama ölçülemedi; 'tablet' seçeneği gösterilmiyor.",
        });
        return heard == true;
    }

    // ---- Dosya ----

    Saved State => _saved ??= Load();

    Saved Load()
    {
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) is { Restore: not null, CapturedWhileMuted: not null } s) return s;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { log?.Invoke($"Ses kaydı okunamadı: {ex.Message}"); }
        return new Saved();
    }

    /// <summary>Kayıt yazılamazsa susturma da yapılmaz: çökerse PC sessiz kalırdı.</summary>
    Change Add(Change c)
    {
        State.Restore.Add(c);
        if (Save()) return c;
        State.Restore.Remove(c);
        throw new InvalidOperationException("Ses kaydı yazılamadığı için PC hoparlörü susturulmadı.");
    }

    void Remove(Change c)
    {
        State.Restore.RemoveAll(x => ReferenceEquals(x, c));
        Save();
    }

    bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(State));
            File.Move(file + ".tmp", file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log?.Invoke($"Ses kaydı yazılamadı: {ex.Message}"); return false; }
    }
}
