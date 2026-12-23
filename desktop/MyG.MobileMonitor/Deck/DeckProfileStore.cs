using System.Text.Json;
using System.Text.Json.Serialization;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Deck;

public enum DeckUpdateStatus { Ok, Conflict, NotFound, Invalid, LimitReached }

/// <summary>
/// Güncelleme sonucu. <see cref="DeckUpdateStatus.Ok"/>: yeni profil; <see cref="DeckUpdateStatus.Conflict"/>: PC'deki güncel
/// profil (istemci bunu alıp değişikliğini yeniden uygular); <see cref="DeckUpdateStatus.Invalid"/>: hata listesi.
/// </summary>
public sealed record DeckUpdateResult(DeckUpdateStatus Status, DeckProfile? Profile, IReadOnlyList<string> Errors)
{
    internal static DeckUpdateResult Of(DeckUpdateStatus s, DeckProfile? p = null, IReadOnlyList<string>? e = null) => new(s, p, e ?? []);
}

/// <summary>
/// Deck profillerinin tek doğru kaynağı (<c>deck-profiles.json</c>). Her kayıt revizyonu bir artırır; güncelleme
/// <c>baseRevision</c> güncel revizyonla aynı değilse reddedilir (sessiz üzerine yazma yok). Varsayılan ortak profil
/// her zaman vardır ve silinemez. Yazma atomiktir; okunamayan dosya ezilmez, yedeklenir.
/// </summary>
public sealed class DeckProfileStore
{
    public const int SchemaVersion = 1;
    public const string DefaultProfileId = "default";
    public const int MaxProfiles = 32;

    public static string DefaultPath => Path.Combine(AppSettings.DataDir, "deck-profiles.json");

    /// <summary>Profil dosyası ve Deck protokolü için ortak JSON biçimi (camelCase, enum metin).</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    readonly string _path;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly Dictionary<string, DeckProfile> _profiles = new(StringComparer.Ordinal);

    /// <summary>Kaydedilen her değişiklik (oluşturma/güncelleme). Kilit dışında tetiklenir; <c>profile.changed</c> yayını buna bağlanır.</summary>
    public event Action<DeckProfile>? Changed;

    /// <summary>Silinen profil kimliği.</summary>
    public event Action<string>? Deleted;

    public string? LoadWarning { get; private set; }

    public DeckProfileStore(string path, TimeProvider? time = null)
    {
        _path = path;
        _time = time ?? TimeProvider.System;
        bool fileOk = Load();
        // Hiç düzenlenmemiş varsayılan profil (ilk sürümlerde boştu, sonra DeckTemplates.Previous) güncel hazır panelle değiştirilir
        _profiles.TryGetValue(DefaultProfileId, out var def);
        bool untouched = def is not null && (def.Revision == 1 && def.Content.Pages.All(p => p.Widgets.Count == 0)
            || DeckTemplates.Previous.Any(t => JsonSerializer.Serialize(def.Content, JsonOptions) == JsonSerializer.Serialize(t(), JsonOptions)));
        if (def is null || untouched)
        {
            _profiles[DefaultProfileId] = new DeckProfile
            {
                Id = DefaultProfileId, Revision = untouched ? def!.Revision + 1 : 1, UpdatedUtc = _time.GetUtcNow(),
                Content = DeckTemplates.Default(),
            };
            if (fileOk)
                try { lock (_gate) SaveLocked(); } catch (IOException) { /* bir sonraki yazmada kaydedilir */ }
        }
    }

    sealed class FileModel
    {
        public int SchemaVersion { get; set; }
        public List<DeckProfile> Profiles { get; set; } = new();
    }

    /// <returns>Dosya yoksa ya da sorunsuz okunduysa true; okunamadıysa (yedeklendi) false.</returns>
    bool Load()
    {
        if (!File.Exists(_path)) return true;
        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path), JsonOptions)
                ?? throw new InvalidDataException("Deck profil dosyası boş.");
            if (model.SchemaVersion is < 1 or > SchemaVersion)
                throw new InvalidDataException($"Desteklenmeyen Deck profil şeması: {model.SchemaVersion}");
            var skipped = new List<string>();
            foreach (var p in model.Profiles)
            {
                if (p is null || !DeckProfileValidator.IsValidId(p.Id) || p.Revision < 1 || DeckProfileValidator.Validate(p.Content).Count > 0)
                    skipped.Add(p?.Id ?? "?");
                else _profiles[p.Id] = p;
            }
            if (skipped.Count > 0) LoadWarning = $"Geçersiz Deck profilleri yüklenmedi: {string.Join(", ", skipped)}";
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or NotSupportedException)
        {
            var backup = $"{_path}.bad-{DateTime.UtcNow:yyyyMMddHHmmss}";
            try { File.Copy(_path, backup, overwrite: true); } catch (IOException) { backup = "(yedeklenemedi)"; }
            _profiles.Clear();
            LoadWarning = $"Deck profilleri okunamadı ({ex.Message}). Eski dosya yedeklendi: {backup}";
            return false;
        }
    }

    public IReadOnlyList<DeckProfile> GetAll()
    {
        lock (_gate) return _profiles.Values.OrderBy(p => p.Id == DefaultProfileId ? 0 : 1).ThenBy(p => p.Id, StringComparer.Ordinal).Select(Clone).ToList();
    }

    public DeckProfile? Get(string id)
    {
        lock (_gate) return _profiles.TryGetValue(id, out var p) ? Clone(p) : null;
    }

    /// <summary>Cihaza atanmış profil; atama yoksa ya da profil silinmişse varsayılan profil.</summary>
    public DeckProfile Resolve(string? id) => (id is null ? null : Get(id)) ?? Get(DefaultProfileId)!;

    public DeckUpdateResult Update(string id, long baseRevision, DeckProfileContent content)
    {
        var errors = DeckProfileValidator.Validate(content);
        DeckProfile saved;
        lock (_gate)
        {
            if (!_profiles.TryGetValue(id, out var current)) return DeckUpdateResult.Of(DeckUpdateStatus.NotFound);
            if (current.Revision != baseRevision) return DeckUpdateResult.Of(DeckUpdateStatus.Conflict, Clone(current));
            if (errors.Count > 0) return DeckUpdateResult.Of(DeckUpdateStatus.Invalid, e: errors);
            saved = new DeckProfile { Id = id, Revision = current.Revision + 1, UpdatedUtc = _time.GetUtcNow(), Content = CloneContent(content) };
            Commit(id, saved, current);
        }
        Changed?.Invoke(Clone(saved));
        return DeckUpdateResult.Of(DeckUpdateStatus.Ok, Clone(saved));
    }

    public DeckUpdateResult Create(DeckProfileContent content)
    {
        var errors = DeckProfileValidator.Validate(content);
        if (errors.Count > 0) return DeckUpdateResult.Of(DeckUpdateStatus.Invalid, e: errors);
        DeckProfile saved;
        lock (_gate)
        {
            if (_profiles.Count >= MaxProfiles) return DeckUpdateResult.Of(DeckUpdateStatus.LimitReached, e: [$"En çok {MaxProfiles} Deck profili olabilir."]);
            var id = Guid.NewGuid().ToString("N");
            saved = new DeckProfile { Id = id, Revision = 1, UpdatedUtc = _time.GetUtcNow(), Content = CloneContent(content) };
            Commit(id, saved, null);
        }
        Changed?.Invoke(Clone(saved));
        return DeckUpdateResult.Of(DeckUpdateStatus.Ok, Clone(saved));
    }

    /// <summary>Profili siler. Varsayılan profil silinemez; silinen profile atanmış cihazlar varsayılana düşer (<see cref="Resolve"/>).</summary>
    public bool Delete(string id)
    {
        if (id == DefaultProfileId) throw new InvalidOperationException("Varsayılan Deck profili silinemez.");
        lock (_gate)
        {
            if (!_profiles.Remove(id, out var old)) return false;
            try { SaveLocked(); }
            catch { _profiles[id] = old; throw; }
        }
        Deleted?.Invoke(id);
        return true;
    }

    /// <summary>Bellek ve diski birlikte günceller; disk yazılamazsa bellek eski haline döner.</summary>
    void Commit(string id, DeckProfile saved, DeckProfile? previous)
    {
        _profiles[id] = saved;
        try { SaveLocked(); }
        catch
        {
            if (previous is null) _profiles.Remove(id); else _profiles[id] = previous;
            throw;
        }
    }

    void SaveLocked()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var model = new FileModel { SchemaVersion = SchemaVersion, Profiles = _profiles.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToList() };
        var tmp = _path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, model, JsonOptions);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, _path, overwrite: true);
    }

    static DeckProfile Clone(DeckProfile p) => JsonSerializer.Deserialize<DeckProfile>(JsonSerializer.SerializeToUtf8Bytes(p, JsonOptions), JsonOptions)!;
    static DeckProfileContent CloneContent(DeckProfileContent c) => JsonSerializer.Deserialize<DeckProfileContent>(JsonSerializer.SerializeToUtf8Bytes(c, JsonOptions), JsonOptions)!;
}
