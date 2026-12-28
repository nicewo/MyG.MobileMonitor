using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyG.MobileMonitor.Deck.Protocol;

/// <summary>
/// Her WebSocket mesajının zarfı. <see cref="ReplyTo"/>, yanıtın ait olduğu isteğin <see cref="MessageId"/>'sidir.
/// Cihaz kimliği zarfta taşınmaz: oturumun kimliği TLS istemci sertifikasından gelir.
/// </summary>
public sealed record DeckEnvelope
{
    public int Version { get; init; }
    public required string MessageId { get; init; }
    public required string Type { get; init; }
    public DateTimeOffset TimestampUtc { get; init; }
    public string? ReplyTo { get; init; }
    public JsonElement Payload { get; init; }
}

public static class DeckMessageTypes
{
    public const string SessionHello = "session.hello", SessionReady = "session.ready", SessionClose = "session.close";
    public const string Ping = "ping", Pong = "pong", Error = "error";
    public const string ProfileList = "profile.list", ProfileListResult = "profile.list.result";
    public const string ProfileGet = "profile.get", ProfileUpdate = "profile.update";
    public const string ProfileSnapshot = "profile.snapshot", ProfileChanged = "profile.changed";
    public const string TelemetrySubscribe = "telemetry.subscribe", TelemetrySnapshot = "telemetry.snapshot", TelemetryDelta = "telemetry.delta";
    public const string WidgetCommand = "widget.command", WidgetCommandResult = "widget.command.result";
    public const string ShortcutList = "shortcut.list", ShortcutListResult = "shortcut.list.result";
    public const string ClipboardSubscribe = "clipboard.subscribe", ClipboardItems = "clipboard.items";
    /// <summary>PC'de öne gelen programın sayfası.</summary>
    public const string PageFocus = "page.focus";

    /// <summary>Yalnız mod oturumunda: istemciden <c>mode.set</c>, PC'den <c>mode.changing</c> ve <c>mode.state</c>.</summary>
    public const string ModeSet = "mode.set", ModeChanging = "mode.changing", ModeState = "mode.state";
    /// <summary>
    /// Yalnız mod ve arka plan şarj oturumunda. PC'den <c>charge.subscribe</c>, cihazdan <c>charge.report</c>. Abonelik aynı zamanda yetenek
    /// bildirimidir: cihaz, abonelik gelmeden rapor göndermez (eski PC hiç abone olmaz, eski uygulama aboneliği yok sayar).
    /// </summary>
    public const string ChargeSubscribe = "charge.subscribe", ChargeReport = "charge.report";

    /// <summary>
    /// Yalnız mod oturumunda. PC'den <c>session.state</c> (bağlanınca ve değişince), tabletten <c>session.set</c>. Durumun gelmesi yetenek
    /// bildirimidir: tablet, <c>session.state</c> gelmeden istek göndermez (eski PC hiç göndermez, eski uygulama yok sayar).
    /// </summary>
    public const string SessionState = "session.state", SessionSet = "session.set";

    /// <summary>İstemcinin gönderebileceği tipler; diğerleri <see cref="DeckErrorCodes.UnknownType"/> ile reddedilir.</summary>
    public static readonly IReadOnlySet<string> FromClient = new HashSet<string>(StringComparer.Ordinal)
        { SessionHello, SessionClose, Ping, Pong, ProfileList, ProfileGet, ProfileUpdate, TelemetrySubscribe, WidgetCommand, ShortcutList, ModeSet, ClipboardSubscribe, ChargeReport, SessionSet };
}

public static class DeckErrorCodes
{
    public const string BadRequest = "bad_request", UnsupportedVersion = "unsupported_version", UnknownType = "unknown_type";
    public const string TooLarge = "too_large", RateLimited = "rate_limited", Replay = "replay", Forbidden = "forbidden";
    public const string Conflict = "conflict", NotFound = "not_found", Invalid = "invalid", Internal = "internal";
    public const string ConfirmRequired = "confirm_required", CommandFailed = "command_failed";
}

// ---- Oturum ----
/// <summary>İstemcinin ilk mesajı. Desteklediği en yüksek protokol sürümünü ve ekran sınıfını bildirir.</summary>
public sealed record SessionHello(int ProtocolVersion, string AppVersion, DeckScreenClass ScreenClass);

/// <summary>Kimlik doğrulandıktan sonra sunucunun yanıtı. Kimlik ve yetkiler PC'deki kayıttan gelir.
/// <see cref="TabletAudio"/>: PC, <c>audio.tablet</c> ölçümünü ve <c>/audio/v1</c> yolunu tanır; tablet ikisini de yalnız bunu gördüyse kullanır.</summary>
public sealed record SessionReady(int ProtocolVersion, string DeviceId, string DeviceName, bool CanEditDeck, string ProfileId, long ProfileRevision, bool CanControlPc = false, bool TabletAudio = false);

public sealed record SessionClose(string Reason);

public sealed record Empty;

// ---- Profil ----
public sealed record ProfileSummary(string Id, string Name, long Revision);
public sealed record ProfileListResult(List<ProfileSummary> Profiles);

/// <summary><see cref="ProfileId"/> boşsa cihaza atanmış profil döner.</summary>
public sealed record ProfileGet(string? ProfileId);
public sealed record ProfileUpdate(string ProfileId, long BaseRevision, DeckProfileContent Content);
public sealed record ProfileSnapshot(DeckProfile Profile);

/// <summary>Kaydedilen değişiklik bağlı tüm istemcilere itilir.</summary>
public sealed record ProfileChanged(DeckProfile Profile);

// ---- Telemetri ----
/// <summary>Abone olunan ölçümlerin tamamı (öncekinin yerine geçer). Boş liste aboneliği bitirir. İstemci yalnız görünür widget'larınkini ister.</summary>
public sealed record TelemetrySubscribe(List<string> Metrics);
public sealed record TelemetryMetricState(string Id, string Unit, string Status, double? Value, List<double?> History, string? Text = null);
/// <summary>Abonelik yanıtı: güncel durum + sınırlı geçmiş (eskiden yeniye, örnek aralığı <see cref="IntervalMs"/>).</summary>
public sealed record TelemetrySnapshot(int IntervalMs, List<TelemetryMetricState> Metrics);
public sealed record TelemetryValue(string Id, string Status, double? Value, string? Text = null);
/// <summary>Yalnız değişen değerler.</summary>
public sealed record TelemetryDelta(List<TelemetryValue> Values);

// ---- Kullanım modu ----
public sealed record ModeSet(Devices.DeviceMode Mode);
public sealed record ModeState(Devices.DeviceMode Mode);

// ---- Yayın sürerken değiştirilenler ----
/// <summary>Extend: tablet ek ekran (sanal ekran). Mirror: tablet PC'nin bir ekranını gösterir; Windows düzeni değişmez.</summary>
public enum SessionDisplay { Extend, Mirror }

/// <summary>Both: PC ve tablet duyar. Pc: tablet kendi çıkışını kısar. Tablet: PC hoparlörü susar.</summary>
public enum SessionAudio { Both, Pc, Tablet }

/// <summary>Yinelenebilecek PC ekranı. <see cref="Id"/> yalnız <c>session.set</c>'te geri gönderilir.</summary>
public sealed record SessionScreen(string Id, string Name, bool Primary);

/// <summary><see cref="Screen"/>: yinelenen ekran, Genişlet'te null. <see cref="CanSwitch"/> false: izin yok, yayın yok ya da ikinci bir tablet yayın alıyor.
/// <see cref="Audio"/> bütün tabletlere ortaktır. <see cref="AudioModes"/>: şu an seçilebilenler; boşsa bu cihaz sesi değiştiremez.
/// <see cref="Addresses"/>: PC'nin yerel IPv4 adresleri; tablet kablo çekilince Wi-Fi adresini buradan bilir (kimlik yine sertifikayla doğrulanır).
/// <see cref="WifiMaxKbps"/>: USB modunda, Wi-Fi'ye geçen yayının bit hızı tavanı. İkisi de bilinmiyorsa gönderilmez.</summary>
public sealed record SessionState(SessionDisplay Display, string? Screen, List<SessionScreen> Screens, bool CanSwitch,
    SessionAudio Audio = SessionAudio.Both, List<SessionAudio>? AudioModes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<string>? Addresses = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? WifiMaxKbps = null);

/// <summary>Ekran, ses ya da ikisi birden; verilmeyen değişmez. <see cref="Screen"/> verilmezse Windows ana ekranı yinelenir.</summary>
public sealed record SessionSet(SessionDisplay? Display = null, string? Screen = null, SessionAudio? Audio = null)
{
    /// <summary>Ekran yalnız Yinele'de verilebilir. Metot: özellik olsaydı mesaj alanı sayılırdı.</summary>
    public bool IsValid() => (Display is not null || Audio is not null)
        && (Display is not { } d || Enum.IsDefined(d)) && (Audio is not { } a || Enum.IsDefined(a))
        && (Screen is null || (Display == SessionDisplay.Mirror && Screen.Length is > 0 and <= 64));
}

// ---- Şarj gücü ----
/// <summary><see cref="Background"/>: bu PC arka plan şarj oturumunu (<c>/charge/v1</c>) tanır; cihaz o yolu yalnız bunu gördüyse dener.</summary>
public sealed record ChargeSubscribe(bool Enabled, bool Background);

/// <summary>
/// Cihazın batarya ölçümü. <see cref="Ma"/>: + bataryaya giriyor, - bataryadan çıkıyor; <see cref="Mv"/>: batarya voltajı.
/// Yalnız gösterilir, diske ve günlüğe yazılmaz.
/// </summary>
public sealed record ChargeReport(int Ma, int Mv, int Level, bool Plugged, string Status, string Model)
{
    public const string Charging = "charging", Discharging = "discharging", Full = "full", NotCharging = "not_charging";
    public const int MaxModelLength = 64;

    /// <summary>Değerler sınırlar içinde mi. Metot: özellik olsaydı mesaj alanı sayılırdı.</summary>
    public bool IsValid() => Ma is >= -15000 and <= 15000 && Mv is >= 2500 and <= 5000 && Level is >= 0 and <= 100
        && Status is Charging or Discharging or Full or NotCharging
        && !string.IsNullOrWhiteSpace(Model) && Model.Length <= MaxModelLength && !Model.Any(char.IsControl);
}

// ---- Komut ----
/// <summary>
/// Dokunulan widget ve düğmesi (<c>run</c>, <c>playPause</c>, <c>set</c>…). Ne çalışacağı PC'deki profilden okunur.
/// <see cref="Confirmed"/>: kullanıcı tablette onayladı (yalnız onay isteyen eylemlerde aranır).
/// </summary>
public sealed record WidgetCommand(string WidgetId, string Command, double? Value = null, bool Confirmed = false);
public sealed record WidgetCommandResult(string WidgetId);

/// <summary>Öndeki programa ait sayfa; o program için sayfa yoksa null (tablet önceki sayfasına döner).</summary>
public sealed record PageFocus(string? PageId);

/// <summary>Pano widget'ı görünürken açık. Kontrol izni ister; yanıt ve sonraki değişiklikler <c>clipboard.items</c> ile gelir.</summary>
public sealed record ClipboardSubscribe(bool Active);
/// <summary><see cref="Text"/> en çok <c>4000</c> karakter; daha uzunsa <see cref="Truncated"/>. Yapıştırma kimlikle yapılır, tam metin PC'dedir.</summary>
public sealed record ClipboardEntry(long Id, string Text, bool Truncated);
public sealed record ClipboardItems(List<ClipboardEntry> Items);

/// <summary>Kısayolların görünümü. Hedef (dosya yolu, adres, tuşlar) istemciye gönderilmez.</summary>
public sealed record ShortcutSummary(string Id, string Title, DeckShortcutKind Kind, string? Icon);
public sealed record ShortcutListResult(List<ShortcutSummary> Shortcuts);

/// <summary>Hata. <c>conflict</c>'te <see cref="Current"/> PC'deki güncel profildir; <c>invalid</c>'de <see cref="Details"/> doğrulama hatalarıdır.</summary>
public sealed record DeckError(string Code, string Message, List<string>? Details = null, DeckProfile? Current = null);
