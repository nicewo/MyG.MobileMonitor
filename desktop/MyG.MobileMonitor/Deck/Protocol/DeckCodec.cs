using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MyG.MobileMonitor.Deck.Protocol;

/// <summary>Sınır ihlalinde istemciye <c>error</c> olarak dönen hata. Mesaj kullanıcıya gösterilebilir; gizli bilgi içermez.</summary>
public sealed class DeckProtocolException(string code, string message, string? replyTo = null) : Exception(message)
{
    public string Code { get; } = code;
    public string? ReplyTo { get; } = replyTo;
}

/// <summary>
/// Güvenilmeyen girdinin tek giriş noktası. Sıra: boyut → JSON (derinlik sınırlı) → zarf alanları → sürüm → tip.
/// Payload yalnız tipli kayıtlara çözülür; bilinmeyen alan, eksik zorunlu alan veya null kabul edilmez.
/// </summary>
public static partial class DeckCodec
{
    public const int CurrentVersion = 1;

    /// <summary>
    /// Tek mesaj üst sınırı. En büyük geçerli profil (16 sayfa × 48 widget, üç yerleşim, tüm başlıklar \u-kaçışlı)
    /// bunun altında kalır; test bunu doğrular.
    /// </summary>
    public const int MaxMessageBytes = 1024 * 1024;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 16,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // HTML'e gömülmez; Türkçe karakter kaçışsız, mesaj küçük kalır
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex MessageIdPattern();

    public static DeckEnvelope Decode(ReadOnlySpan<byte> utf8, int maxBytes = MaxMessageBytes)
    {
        if (utf8.Length > maxBytes) throw new DeckProtocolException(DeckErrorCodes.TooLarge, $"Mesaj {maxBytes} bayt sınırını aşıyor.");
        DeckEnvelope? e;
        try { e = JsonSerializer.Deserialize<DeckEnvelope>(utf8, Json); }
        catch (JsonException) { throw new DeckProtocolException(DeckErrorCodes.BadRequest, "Mesaj geçerli bir zarf değil."); }
        if (e is null || e.MessageId is null || !MessageIdPattern().IsMatch(e.MessageId))
            throw new DeckProtocolException(DeckErrorCodes.BadRequest, "Geçersiz messageId.");
        if (e.Version != CurrentVersion)
            throw new DeckProtocolException(DeckErrorCodes.UnsupportedVersion, $"Desteklenen protokol sürümü: {CurrentVersion}.", e.MessageId);
        if (e.Type is null || !DeckMessageTypes.FromClient.Contains(e.Type))
            throw new DeckProtocolException(DeckErrorCodes.UnknownType, $"Bilinmeyen ya da istemciye kapalı mesaj tipi: '{e.Type}'.", e.MessageId);
        if (e.TimestampUtc == default)
            throw new DeckProtocolException(DeckErrorCodes.BadRequest, "timestampUtc eksik.", e.MessageId);
        if (e.Payload.ValueKind != JsonValueKind.Object)
            throw new DeckProtocolException(DeckErrorCodes.BadRequest, "payload bir nesne olmalı.", e.MessageId);
        return e;
    }

    public static T ReadPayload<T>(DeckEnvelope e)
    {
        try { return e.Payload.Deserialize<T>(Json) ?? throw new JsonException(); }
        catch (JsonException) { throw new DeckProtocolException(DeckErrorCodes.BadRequest, $"'{e.Type}' içeriği geçersiz.", e.MessageId); }
    }

    public static byte[] Encode<T>(string type, T payload, TimeProvider time, string? replyTo = null) =>
        JsonSerializer.SerializeToUtf8Bytes(new DeckEnvelope
        {
            Version = CurrentVersion,
            MessageId = Guid.NewGuid().ToString(),
            Type = type,
            TimestampUtc = time.GetUtcNow(),
            ReplyTo = replyTo,
            Payload = JsonSerializer.SerializeToElement(payload, Json),
        }, Json);

    public static byte[] EncodeError(DeckProtocolException ex, TimeProvider time) =>
        Encode(DeckMessageTypes.Error, new DeckError(ex.Code, ex.Message), time, ex.ReplyTo);
}
