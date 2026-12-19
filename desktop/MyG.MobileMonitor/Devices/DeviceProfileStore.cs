using System.Text.Json;
using System.Text.Json.Serialization;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Devices;

/// <summary>
/// Cihaz profilleri için ayrı, sürümlü depo (<c>devices.json</c>). app.json büyütülmez.
/// Yazma atomiktir (geçici dosya + değiştirme). Okunamayan dosya ezilmez, yedeklenir.
/// </summary>
public sealed class DeviceProfileStore
{
    public const int SchemaVersion = 3;

    public static string DefaultPath => Path.Combine(AppSettings.DataDir, "devices.json");

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    readonly string _path;
    readonly object _gate = new();
    readonly Dictionary<string, DeviceProfile> _profiles = new(StringComparer.Ordinal);

    /// <summary>Eski sürümden (profil deposu yokken) eşleşmiş cihazların aktarımı yapıldı mı.</summary>
    public bool LegacyMigrationDone { get; private set; }

    /// <summary>Dosya okunamadıysa kullanıcıya gösterilecek açıklama; yedek dosya yolu içerir.</summary>
    public string? LoadWarning { get; private set; }

    public DeviceProfileStore(string path)
    {
        _path = path;
        Load();
    }

    sealed class FileModel
    {
        public int SchemaVersion { get; set; }
        public bool LegacyMigrationDone { get; set; }
        public List<DeviceProfile> Devices { get; set; } = new();
    }

    void Load()
    {
        if (!File.Exists(_path)) return;
        bool migrated = false;
        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path), JsonOptions)
                ?? throw new InvalidDataException("Profil dosyası boş.");
            if (model.SchemaVersion is < 1 or > SchemaVersion)
                throw new InvalidDataException($"Desteklenmeyen profil şeması: {model.SchemaVersion}");
            LegacyMigrationDone = model.LegacyMigrationDone;
            foreach (var p in model.Devices)
                if (!string.IsNullOrWhiteSpace(p.DeviceId)) _profiles[p.DeviceId] = p;
            migrated = MigrateProfiles(_profiles.Values);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or NotSupportedException)
        {
            var backup = $"{_path}.bad-{DateTime.UtcNow:yyyyMMddHHmmss}";
            try { File.Copy(_path, backup, overwrite: true); } catch (IOException) { backup = "(yedeklenemedi)"; }
            _profiles.Clear();
            LegacyMigrationDone = false;
            LoadWarning = $"Cihaz profilleri okunamadı ({ex.Message}). Eski dosya yedeklendi: {backup}";
        }
        if (migrated)
            try { lock (_gate) SaveLocked(); } catch (IOException) { /* bir sonraki yazmada kaydedilir */ }
    }

    /// <summary>
    /// v1 → v2: v1'de USB'de profile bağlı Monitör cihazı onaysız bağlanıyordu. Davranış korunur:
    /// Monitör profillerinde "takılınca otomatik başlat" ve "yeniden bağlan" açılır.
    /// v2 → v3: Deck alanları güvenli varsayılanlarla gelir (varsayılan profil, düzenleme kapalı); davranış değişmez.
    /// </summary>
    internal static bool MigrateProfiles(IEnumerable<DeviceProfile> profiles)
    {
        bool changed = false;
        foreach (var p in profiles.Where(p => p.ProfileVersion < DeviceProfile.CurrentVersion))
        {
            if (p.ProfileVersion < 2 && p.PreferredMode == DeviceMode.Monitor)
            {
                p.AutoStartWhenDiscovered = true;
                p.AutoReconnect = true;
            }
            p.ProfileVersion = DeviceProfile.CurrentVersion;
            changed = true;
        }
        return changed;
    }

    public IReadOnlyList<DeviceProfile> GetAll()
    {
        lock (_gate) return _profiles.Values.Select(p => p.Clone()).ToList();
    }

    public DeviceProfile? Get(string deviceId)
    {
        lock (_gate) return _profiles.TryGetValue(deviceId, out var p) ? p.Clone() : null;
    }

    public void Upsert(DeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(profile.DeviceId)) throw new ArgumentException("DeviceId boş olamaz.", nameof(profile));
        lock (_gate)
        {
            _profiles[profile.DeviceId] = profile.Clone();
            SaveLocked();
        }
    }

    public bool Remove(string deviceId)
    {
        lock (_gate)
        {
            if (!_profiles.Remove(deviceId)) return false;
            SaveLocked();
            return true;
        }
    }

    /// <summary>Tek seferlik aktarım: mevcut olmayan profilleri ekler ve bayrağı kalıcı olarak işaretler.</summary>
    public void CompleteLegacyMigration(IEnumerable<DeviceProfile> migrated)
    {
        lock (_gate)
        {
            if (LegacyMigrationDone) return;
            foreach (var p in migrated)
                if (!string.IsNullOrWhiteSpace(p.DeviceId)) _profiles.TryAdd(p.DeviceId, p.Clone());
            LegacyMigrationDone = true;
            SaveLocked();
        }
    }

    void SaveLocked()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var model = new FileModel
        {
            SchemaVersion = SchemaVersion,
            LegacyMigrationDone = LegacyMigrationDone,
            Devices = _profiles.Values.OrderBy(p => p.DeviceId, StringComparer.Ordinal).ToList(),
        };
        var tmp = _path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, model, JsonOptions);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, _path, overwrite: true);
    }
}
