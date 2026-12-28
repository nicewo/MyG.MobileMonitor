using System.Text.Json;
using System.Text.RegularExpressions;
using MyG.MobileMonitor.Audio;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Deck.Commands;

/// <summary>Tablette gösterilen ses çıkışı.</summary>
/// <param name="Hidden">PC'den gizlendi, yalnız kullanımdayken listelenir; tablet, listeden çıkınca "bağlı değil" demez.</param>
public sealed record DeckOutput(string Id, string Name, AudioOutputKind Kind, bool Selected, bool Hidden = false);

/// <summary>PC'nin ses çıkışları: kısa adlarla liste, varsayılan çıkışı değiştirme ve PC'den gizlenen aygıtlar (<c>deck-outputs.json</c>).</summary>
/// <param name="tablet">Sesin Deck tabletine verilmesi; null: sunulmuyor.</param>
public sealed class DeckOutputs(IAudioDevices devices, string file, IDeckAudio? tablet = null)
{
    readonly object _gate = new();
    HashSet<string>? _hidden;

    public static string DefaultPath => Path.Combine(AppSettings.DataDir, "deck-outputs.json");

    /// <summary>Gizlenenler dahil bağlı ve açık çıkışlar.</summary>
    public IReadOnlyList<DeckOutput> All()
    {
        var all = devices.GetOutputs();
        var main = devices.GetDefaultId();
        var names = OutputNames.Simplify(all.Select(o => o.Name).ToList());
        return all.Select((o, i) => new DeckOutput(o.Id, names[i], o.Kind, o.Id == main, IsHidden(o.Id))).ToList();
    }

    /// <summary>Tabletteki liste. Gizlenen aygıt şu an kullanılıyorsa yine görünür; yoksa sesin nereden çıktığı belli olmazdı.
    /// Ses tabletteyken PC çıkışlarının hiçbiri seçili görünmez.</summary>
    public IReadOnlyList<DeckOutput> List()
    {
        bool onTablet = tablet?.DeckActive == true;
        return All().Where(o => o.Selected || !o.Hidden).Select(o => onTablet ? o with { Selected = false } : o).ToList();
    }

    /// <summary>Listenin sonundaki "Tablet" satırı; şu an seçilemiyorsa null.</summary>
    public DeckTabletOutput? Tablet() => tablet?.TabletRow();

    /// <summary>Windows'un varsayılan çıkışını değiştirir. Yalnız o an listelenen kimlik kabul edilir.</summary>
    public void Select(string id)
    {
        var target = List().FirstOrDefault(o => o.Id == id) ?? throw new InvalidOperationException("Bu ses çıkışı artık bağlı değil.");
        if (!devices.SetDefault(id)) throw new InvalidOperationException($"Ses '{target.Name}' çıkışına geçirilemedi.");
    }

    public bool IsHidden(string id) { lock (_gate) return Hidden.Contains(id); }

    /// <summary>Kaydedilemezse <see cref="IOException"/> ya da <see cref="UnauthorizedAccessException"/> atar ve değişmez.</summary>
    public void SetHidden(string id, bool hidden)
    {
        lock (_gate)
        {
            var next = Hidden.ToHashSet(StringComparer.Ordinal);
            if (!(hidden ? next.Add(id) : next.Remove(id))) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(next));
            File.Move(file + ".tmp", file, overwrite: true);
            _hidden = next;
        }
    }

    HashSet<string> Hidden => _hidden ??= Load();

    HashSet<string> Load()
    {
        try { if (File.Exists(file)) return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(file)) ?? []; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }   // okunamazsa bütün aygıtlar görünür
        return [];
    }
}

/// <summary>Windows aygıt adlarını kısaltır: "Hoparlör (Realtek(R) Audio)" → "Hoparlör", "Kulaklık (WH-1000XM4)" → "WH-1000XM4".</summary>
public static partial class OutputNames
{
    [GeneratedRegex(@"\((R|TM|C)\)|[®™©]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Aynı sürücüden ikinci aygıtta Windows'un eklediği sıra: "2- USB Audio Device".</summary>
    [GeneratedRegex(@"^\d+-\s*")]
    private static partial Regex Ordinal();

    /// <summary>Aygıtı ayırt etmeyen tür adları.</summary>
    static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "Hoparlör", "Hoparlörler", "Kulaklık", "Kulaklıklar", "Mikrofonlu Kulaklık", "Kulaklıklı Mikrofon Seti", "Dijital Çıkış", "Dijital Ses",
        "Speaker", "Speakers", "Headphone", "Headphones", "Headset", "Headset Earphone", "Digital Output", "Digital Audio",
    };

    /// <summary>Ürün adı taşımayan ses sürücüleri.</summary>
    static readonly string[] Drivers = ["Realtek", "High Definition Audio", "USB Audio", "USB PnP", "Display Audio", "Intel", "NVIDIA", "AMD ", "Conexant", "Synaptics"];

    static string Clean(string s) => Spaces().Replace(Marks().Replace(s, ""), " ").Trim();

    static (string Name, string Detail) Split(string full)
    {
        full = Clean(full);
        int open = full.IndexOf(" (", StringComparison.Ordinal);
        if (open <= 0 || !full.EndsWith(')')) return (full, "");
        string name = full[..open].Trim(), detail = Ordinal().Replace(full[(open + 2)..^1].Trim(), "");
        if (detail.Length == 0) return (name, "");
        return Generic.Contains(name) && !Drivers.Any(d => detail.Contains(d, StringComparison.OrdinalIgnoreCase)) ? (detail, name) : (name, detail);
    }

    /// <summary>Aynı kısa ad birden çok aygıtta varsa sürücü adı, o da aynıysa sıra numarası eklenir.</summary>
    public static IReadOnlyList<string> Simplify(IReadOnlyList<string> names)
    {
        static bool Repeats(IEnumerable<string> all, string s) => all.Count(x => x.Equals(s, StringComparison.OrdinalIgnoreCase)) > 1;
        var parts = names.Select(Split).ToList();
        var result = parts.Select(p => p.Detail.Length > 0 && Repeats(parts.Select(x => x.Name), p.Name) ? $"{p.Name} · {p.Detail}" : p.Name).ToList();
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        return result.Select(s =>
        {
            if (!Repeats(result, s)) return s;
            used[s] = used.GetValueOrDefault(s) + 1;
            return $"{s} {used[s]}";
        }).ToList();
    }
}
