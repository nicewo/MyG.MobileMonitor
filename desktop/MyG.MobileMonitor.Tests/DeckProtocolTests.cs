using System.Text;
using System.Text.Json;
using MyG.MobileMonitor.Deck;
using MyG.MobileMonitor.Deck.Protocol;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class DeckProtocolTests
{
    readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));

    static byte[] Raw(string type, string payload = "{}", int version = 1, string id = "11111111-2222-3333-4444-555555555555", string ts = "2026-12-20T00:00:00Z") =>
        Encoding.UTF8.GetBytes($$"""{"version":{{version}},"messageId":"{{id}}","type":"{{type}}","timestampUtc":"{{ts}}","payload":{{payload}}}""");

    static string Code(Action a) => Assert.Throws<DeckProtocolException>(a).Code;

    [Fact]
    public void Valid_request_decodes_to_typed_payload()
    {
        var e = DeckCodec.Decode(Raw("profile.update", """{"profileId":"default","baseRevision":3,"content":{"name":"Masaüstü","pages":[{"id":"main","title":"Ana","widgets":[{"id":"c","type":"cpu"}]}]}}"""));
        var u = DeckCodec.ReadPayload<ProfileUpdate>(e);
        Assert.Equal(3, u.BaseRevision);
        Assert.Equal("cpu", u.Content.Pages[0].Widgets[0].Type);
        Assert.Equal(DeckScreenClass.PhoneLandscape, DeckCodec.ReadPayload<SessionHello>(DeckCodec.Decode(Raw("session.hello", """{"protocolVersion":1,"appVersion":"1.0","screenClass":"phoneLandscape"}"""))).ScreenClass);
    }

    [Fact]
    public void Envelope_violations_are_rejected_with_codes()
    {
        Assert.Equal(DeckErrorCodes.TooLarge, Code(() => DeckCodec.Decode(new byte[DeckCodec.MaxMessageBytes + 1])));
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.Decode("{ bozuk"u8)));
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.Decode(Raw("ping", id: "x"))));
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.Decode(Raw("ping", "[]"))));
        Assert.Equal(DeckErrorCodes.UnsupportedVersion, Code(() => DeckCodec.Decode(Raw("ping", version: 2))));
        Assert.Equal(DeckErrorCodes.UnknownType, Code(() => DeckCodec.Decode(Raw("command.run"))));
        Assert.Equal(DeckErrorCodes.UnknownType, Code(() => DeckCodec.Decode(Raw("profile.changed"))));   // yalnız sunucu gönderir
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.Decode(Raw("ping").Concat("x"u8.ToArray()).ToArray())));
        var deep = string.Concat(Enumerable.Repeat("{\"a\":", 20)) + "1" + new string('}', 20);
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.Decode(Raw("ping", deep))));
    }

    [Fact]
    public void Payload_is_strict()
    {
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.ReadPayload<ProfileUpdate>(DeckCodec.Decode(Raw("profile.update", """{"profileId":"default","baseRevision":1,"content":{"name":"P","pages":[]},"script":"rm"}""")))));  // bilinmeyen alan
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.ReadPayload<ProfileUpdate>(DeckCodec.Decode(Raw("profile.update", """{"profileId":"default","content":{"name":"P","pages":[]}}""")))));  // baseRevision eksik
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.ReadPayload<ProfileUpdate>(DeckCodec.Decode(Raw("profile.update", """{"profileId":null,"baseRevision":1,"content":{"name":"P","pages":[]}}""")))));  // null
        Assert.Equal(DeckErrorCodes.BadRequest, Code(() => DeckCodec.ReadPayload<SessionHello>(DeckCodec.Decode(Raw("session.hello", """{"protocolVersion":1,"appVersion":"1","screenClass":2}""")))));  // sayısal enum
        Assert.Null(DeckCodec.ReadPayload<ProfileGet>(DeckCodec.Decode(Raw("profile.get", """{"profileId":null}"""))).ProfileId);
    }

    [Fact]
    public void Encoded_message_round_trips_with_reply_and_camel_case()
    {
        var bytes = DeckCodec.Encode(DeckMessageTypes.ProfileListResult, new ProfileListResult([new("default", "Çalışma", 4)]), _time, replyTo: "req-12345678");
        var json = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"replyTo\":\"req-12345678\"", json);
        Assert.Contains("Çalışma", json);
        using var doc = JsonDocument.Parse(bytes);
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(4, doc.RootElement.GetProperty("payload").GetProperty("profiles")[0].GetProperty("revision").GetInt64());
        var err = Encoding.UTF8.GetString(DeckCodec.EncodeError(new DeckProtocolException(DeckErrorCodes.Forbidden, "Düzenleme izni yok.", "req-12345678"), _time));
        Assert.Contains("\"type\":\"error\"", err);
        Assert.Contains("\"code\":\"forbidden\"", err);
    }

    [Fact]
    public void Largest_valid_profile_update_fits_in_message_limit()
    {
        string Id(string p, int i) => (p + i).PadRight(40, 'x');
        string Title(int i) => new string('ş', DeckProfileValidator.MaxTitle);
        var pages = Enumerable.Range(0, DeckProfileValidator.MaxPages).Select(p =>
        {
            var widgets = Enumerable.Range(0, DeckProfileValidator.MaxWidgetsPerPage).Select(i => new DeckWidget { Id = Id($"w{p}_", i), Type = DeckWidgetTypes.Action, Action = "shortcut:" + Id("s", i), Span = 1, Title = Title(i) }).ToList();
            List<DeckPlacement> Grid(int cols) => widgets.Select((w, i) => new DeckPlacement(w.Id, i % cols, i / cols)).ToList();
            return new DeckPage { Id = Id("p", p), Title = Title(p), Widgets = widgets, Layouts = new DeckLayouts { PhonePortrait = Grid(4), PhoneLandscape = Grid(8), Tablet = Grid(8) } };
        }).ToList();
        var content = new DeckProfileContent { Name = Title(0), Pages = pages };
        Assert.Empty(DeckProfileValidator.Validate(content));

        // İstemci Türkçe karakterleri \u ile kaçışlı gönderebilir: en kötü durum varsayılan kodlayıcı
        var payload = JsonSerializer.Serialize(new ProfileUpdate(Id("id", 0), long.MaxValue, content), new JsonSerializerOptions(DeckCodec.Json) { Encoder = null });
        var raw = Raw("profile.update", payload);
        Assert.True(raw.Length < DeckCodec.MaxMessageBytes, $"{raw.Length} bayt");
        Assert.Equal(DeckProfileValidator.MaxPages, DeckCodec.ReadPayload<ProfileUpdate>(DeckCodec.Decode(raw)).Content.Pages.Count);
    }

    [Fact]
    public void Replay_guard_rejects_duplicates_and_drift_after_anchor()
    {
        var g = new ReplayGuard(_time, capacity: 2);
        DeckEnvelope E(string id, TimeSpan clientOffset) => new() { Version = 1, MessageId = id, Type = "ping", TimestampUtc = _time.GetUtcNow() + clientOffset };

        var skew = TimeSpan.FromHours(-3);                 // cihaz saati 3 saat geri: kabul edilir, sapma sabitlenir
        g.Anchor(_time.GetUtcNow() + skew);
        g.Check(E("aaaaaaaa", skew));
        Assert.Equal(DeckErrorCodes.Replay, Code(() => g.Check(E("aaaaaaaa", skew))));
        Assert.Equal(DeckErrorCodes.Replay, Code(() => g.Check(E("bbbbbbbb", skew - TimeSpan.FromMinutes(5)))));   // bayat

        g.Check(E("cccccccc", skew));
        g.Check(E("dddddddd", skew));                      // kapasite 2: en eski kimlik unutulur
        g.Check(E("aaaaaaaa", skew));
    }
}

