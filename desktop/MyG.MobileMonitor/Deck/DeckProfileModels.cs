using System.Text.RegularExpressions;

namespace MyG.MobileMonitor.Deck;

/// <summary>Yerleşimin ayrı tutulduğu ekran sınıfları. Widget ve sayfa tanımları ortaktır.</summary>
public enum DeckScreenClass { PhonePortrait, PhoneLandscape, Tablet }

/// <summary>
/// Kabul edilen widget tipleri. Listede olmayan tip profilde saklanamaz. Dokunmatik widget'lar yalnız
/// <see cref="DeckCatalog"/> eylemlerini ve PC'de tanımlı kısayolları çalıştırır; istemci komut metni veya betik tanımlayamaz.
/// </summary>
public static class DeckWidgetTypes
{
    public const string Cpu = "cpu", Gpu = "gpu", Ram = "ram", Temperature = "temperature", Disk = "disk", Network = "network";
    public const string Storage = "storage", Battery = "battery", Uptime = "uptime", Process = "process";
    /// <summary>Kontroller: eylem düğmesi, çalan medya, ses düzeyi, mikrofon, parlaklık.</summary>
    public const string Action = "action", Media = "media", Volume = "volume", Mic = "mic", Brightness = "brightness";
    /// <summary>PC'de son kopyalanan metinler; dokununca yapıştırır.</summary>
    public const string Clipboard = "clipboard";
    /// <summary>Uygulama bazlı ses.</summary>
    public const string Mixer = "mixer";
    /// <summary>PC'nin ses çıkışları; dokununca varsayılan çıkış değişir.</summary>
    public const string Outputs = "outputs";
    /// <summary>Yalnız tablette çalışanlar; PC'den veri istemez.</summary>
    public const string Clock = "clock", Timer = "timer", Stopwatch = "stopwatch";

    public static readonly IReadOnlySet<string> Local = new HashSet<string>(StringComparer.Ordinal) { Action, Clock, Timer, Stopwatch, Clipboard };
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        { Cpu, Gpu, Ram, Temperature, Disk, Network, Storage, Battery, Uptime, Process, Action, Media, Volume, Mic, Brightness, Clock, Timer, Stopwatch, Clipboard, Mixer, Outputs };

    /// <summary>Elle genişlik verilmemişse kaplanan sütun sayısı (Android'deki DeckActivity.defaultSpan ile aynı).</summary>
    public static int DefaultSpan(string type) => type switch { Action or Mic => 1, Media or Volume or Brightness or Outputs => 4, Clipboard or Mixer => 8, _ => 2 };

    /// <summary>Kapladığı satır sayısı (Android'deki DeckActivity.rowsOf ile aynı).</summary>
    public static int Rows(string type, int columns) => type is Clipboard or Mixer or Outputs ? columns == 4 ? 3 : 2 : 1;

    public static string Label(string type) => type switch
    {
        Cpu => "CPU", Gpu => "GPU", Ram => "RAM", Temperature => "Sıcaklık", Disk => "Disk hızı", Network => "Ağ hızı",
        Storage => "Boş alan (C:)", Battery => "Pil", Uptime => "Açık kalma süresi", Process => "En çok CPU kullanan",
        Action => "Düğme", Media => "Çalan medya", Volume => "Ses düzeyi", Mic => "Mikrofon", Brightness => "Ekran parlaklığı",
        Clock => "Saat", Timer => "Geri sayım", Stopwatch => "Kronometre", Clipboard => "Son kopyalananlar", Mixer => "Uygulama sesleri", Outputs => "Ses çıkışı", _ => type,
    };
}

public sealed record DeckWidget
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public string? Title { get; init; }
    /// <summary>Yalnız <see cref="DeckWidgetTypes.Action"/>: <see cref="DeckCatalog"/> kimliği ya da <c>shortcut:&lt;kimlik&gt;</c>.</summary>
    public string? Action { get; init; }
    /// <summary>Genişlik (1, 2, 4 sütun); null = tipin varsayılanı.</summary>
    public int? Span { get; init; }
    /// <summary>Yalnız <see cref="DeckWidgetTypes.Timer"/>: geri sayım dakikası; null = 25.</summary>
    public int? Minutes { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public int EffectiveSpan => Span ?? DeckWidgetTypes.DefaultSpan(Type);
}

/// <summary>Widget'ın ızgaradaki yeri. Sütun/satır 0'dan başlar.</summary>
public sealed record DeckPlacement(string WidgetId, int Column, int Row, int ColumnSpan = 1, int RowSpan = 1);

/// <summary>Ekran sınıfına göre yerleşim. Bir sınıf boşsa istemci widget sırasına göre otomatik dizer.</summary>
public sealed record DeckLayouts
{
    public List<DeckPlacement>? PhonePortrait { get; init; }
    public List<DeckPlacement>? PhoneLandscape { get; init; }
    public List<DeckPlacement>? Tablet { get; init; }

    public List<DeckPlacement>? For(DeckScreenClass c) => c switch
    {
        DeckScreenClass.PhonePortrait => PhonePortrait,
        DeckScreenClass.PhoneLandscape => PhoneLandscape,
        _ => Tablet,
    };

    /// <summary>Izgara sütun sayısı (ekran sınıfına göre sabit).</summary>
    public static int Columns(DeckScreenClass c) => c == DeckScreenClass.PhonePortrait ? 4 : 8;
    public const int MaxRows = 32;
}

public sealed record DeckPage
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public List<DeckWidget> Widgets { get; init; } = new();
    public DeckLayouts Layouts { get; init; } = new();
    /// <summary>Bu programlardan biri PC'de öndeyken sayfa kendiliğinden açılır (uzantısız süreç adı, ör. <c>chrome</c>). Boşsa sıradan sayfa.</summary>
    public List<string>? Apps { get; init; }
}

/// <summary>Kullanıcının düzenlediği kısım; <c>profile.update</c> bunu taşır. Revizyon ve kimlik depoya aittir.</summary>
public sealed record DeckProfileContent
{
    public required string Name { get; init; }
    public List<DeckPage> Pages { get; init; } = new();
}

/// <summary>PC'de saklanan Deck profili (tek doğru kaynak). <see cref="Revision"/> her kayıtta bir artar.</summary>
public sealed record DeckProfile
{
    public required string Id { get; init; }
    public long Revision { get; init; }
    public DateTimeOffset UpdatedUtc { get; init; }
    public required DeckProfileContent Content { get; init; }
}

/// <summary>Profil içeriği kuralları: sınırlar, tekil kimlikler, tip allowlist'i, ızgara sınırları ve çakışmasız yerleşim.</summary>
public static partial class DeckProfileValidator
{
    public const int MaxPages = 16, MaxWidgetsPerPage = 48, MaxTitle = 64, MaxErrors = 20, MaxApps = 12;

    [GeneratedRegex(@"^[\w .()+-]{1,64}$")]
    private static partial Regex AppPattern();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    /// <summary>Hazır eylem ya da biçimi doğru kısayol kimliği. Silinmiş kısayol profili bozmaz; dokununca hata gösterilir.</summary>
    static bool IsValidAction(string? a) => DeckCatalog.Find(a) is not null
        || a is not null && a.StartsWith(DeckShortcutStore.ActionPrefix, StringComparison.Ordinal) && IsValidId(a[DeckShortcutStore.ActionPrefix.Length..]);

    public static IReadOnlyList<string> Validate(DeckProfileContent? c)
    {
        var e = new List<string>();
        void Err(string m) { if (e.Count < MaxErrors) e.Add(m); }
        if (c is null) { Err("Profil içeriği boş."); return e; }
        if (string.IsNullOrWhiteSpace(c.Name) || c.Name.Length > MaxTitle) Err($"Profil adı 1-{MaxTitle} karakter olmalı.");
        if (c.Pages is null || c.Pages.Count is 0 or > MaxPages) { Err($"Sayfa sayısı 1-{MaxPages} olmalı."); return e; }

        var pageIds = new HashSet<string>(StringComparer.Ordinal);
        var widgetIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in c.Pages)
        {
            if (p is null) { Err("Boş sayfa."); continue; }
            if (!IsValidId(p.Id)) Err($"Geçersiz sayfa kimliği: '{p.Id}'.");
            else if (!pageIds.Add(p.Id)) Err($"Sayfa kimliği tekrarlanıyor: '{p.Id}'.");
            if (string.IsNullOrWhiteSpace(p.Title) || p.Title.Length > MaxTitle) Err($"'{p.Id}' sayfa başlığı 1-{MaxTitle} karakter olmalı.");
            if (p.Apps is { } apps && (apps.Count > MaxApps || apps.Any(a => a is null || !AppPattern().IsMatch(a)))) Err($"'{p.Id}' program listesi geçersiz (en çok {MaxApps}).");
            var widgets = p.Widgets ?? new();
            if (widgets.Count > MaxWidgetsPerPage) Err($"'{p.Id}' sayfasında en çok {MaxWidgetsPerPage} widget olabilir.");

            var onPage = new HashSet<string>(StringComparer.Ordinal);
            foreach (var w in widgets)
            {
                if (w is null) { Err($"'{p.Id}' sayfasında boş widget."); continue; }
                if (!IsValidId(w.Id)) Err($"Geçersiz widget kimliği: '{w.Id}'.");
                else if (!widgetIds.Add(w.Id)) Err($"Widget kimliği tekrarlanıyor: '{w.Id}'.");
                else onPage.Add(w.Id);
                if (w.Type is null || !DeckWidgetTypes.All.Contains(w.Type)) Err($"Desteklenmeyen widget tipi: '{w.Type}'.");
                if (w.Type == DeckWidgetTypes.Action ? !IsValidAction(w.Action) : w.Action is not null) Err($"'{w.Id}' için geçersiz eylem: '{w.Action}'.");
                if (w.Span is not (null or 1 or 2 or 4)) Err($"'{w.Id}' genişliği 1, 2 ya da 4 olmalı.");
                if (w.Minutes is { } min && (w.Type != DeckWidgetTypes.Timer || min is < 1 or > 600)) Err($"'{w.Id}' süresi 1-600 dakika olmalı.");
                if (w.Title is { Length: > MaxTitle }) Err($"'{w.Id}' başlığı en çok {MaxTitle} karakter olabilir.");
            }
            foreach (var sc in Enum.GetValues<DeckScreenClass>())
                ValidateLayout(p.Id, sc, p.Layouts?.For(sc), onPage, Err);
        }
        return e;
    }

    static void ValidateLayout(string pageId, DeckScreenClass sc, List<DeckPlacement>? layout, HashSet<string> onPage, Action<string> err)
    {
        if (layout is null) return;
        int cols = DeckLayouts.Columns(sc);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var occupied = new bool[cols, DeckLayouts.MaxRows];
        foreach (var pl in layout)
        {
            var where = $"'{pageId}' / {sc}";
            if (pl is null) { err($"{where}: boş yerleşim."); continue; }
            if (pl.WidgetId is null || !onPage.Contains(pl.WidgetId)) { err($"{where}: sayfada olmayan widget '{pl.WidgetId}'."); continue; }
            if (!used.Add(pl.WidgetId)) { err($"{where}: '{pl.WidgetId}' birden çok kez yerleştirilmiş."); continue; }
            if (pl.Column < 0 || pl.Row < 0 || pl.ColumnSpan < 1 || pl.RowSpan < 1
                || pl.Column + pl.ColumnSpan > cols || pl.Row + pl.RowSpan > DeckLayouts.MaxRows)
            { err($"{where}: '{pl.WidgetId}' ızgara dışında ({cols} sütun, {DeckLayouts.MaxRows} satır)."); continue; }
            bool overlap = false;
            for (int x = pl.Column; x < pl.Column + pl.ColumnSpan; x++)
                for (int y = pl.Row; y < pl.Row + pl.RowSpan; y++)
                {
                    if (occupied[x, y]) overlap = true;
                    occupied[x, y] = true;
                }
            if (overlap) err($"{where}: '{pl.WidgetId}' başka bir widget ile çakışıyor.");
        }
    }
}
