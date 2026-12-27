namespace MyG.MobileMonitor.Screens;

/// <summary>Bir yoklamada görülenler.</summary>
/// <param name="SessionAlive">Motorda sanal ekranlı oturum sürüyor (kopan cihazın oturumu da sürer; uygulama kapatılınca biter).</param>
/// <param name="SelectionKept">Motor hâlâ bizim seçtiğimiz ekranı tutuyor.</param>
/// <param name="ScreenPresent">Seçilen ekran Windows'ta bağlı.</param>
/// <param name="Streaming">Şu an yayın alan cihazlar.</param>
public sealed record MirrorObservation(bool SessionAlive, bool SelectionKept, bool ScreenPresent, IReadOnlySet<string> Streaming);

/// <summary>
/// "Yinele" seçiminin ömrü (saf durum makinesi). Seçimi yapan cihaz koparsa <see cref="HoldTime"/> kadar beklenir; geri gelirse
/// aynı ekranla sürer. Süre dolarsa, oturum biterse, ekran sökülürse ya da o yokken başka cihaz bağlanırsa Genişlet'e dönülür.
/// </summary>
public sealed class MirrorHold(TimeProvider time)
{
    public static readonly TimeSpan HoldTime = TimeSpan.FromMinutes(10);
    /// <summary>Kilit ekranı ya da çözünürlük değişiminde ekran kısa süre kaybolabilir.</summary>
    public static readonly TimeSpan ScreenGrace = TimeSpan.FromSeconds(10);

    DateTimeOffset? _ownerGone, _screenGone;

    /// <summary>Seçimi yapan cihaz; Genişlet'te null.</summary>
    public string? Owner { get; private set; }
    /// <summary>Yinelenen ekran; Genişlet'te null.</summary>
    public string? Screen { get; private set; }
    public bool Active => Screen is not null;

    public void Begin(string owner, string screen)
    {
        (Owner, Screen) = (owner, screen);
        _ownerGone = _screenGone = null;
    }

    public void End()
    {
        Owner = Screen = null;
        _ownerGone = _screenGone = null;
    }

    /// <returns>true: Genişlet'e dönülmeli. Durum <see cref="End"/> çağrılana kadar korunur; dönüş başarısızsa sonraki yoklamada yine istenir.</returns>
    public bool ShouldEnd(MirrorObservation o)
    {
        if (!Active) return false;
        if (!o.SessionAlive || !o.SelectionKept) return true;
        var now = time.GetUtcNow();
        _screenGone = o.ScreenPresent ? null : _screenGone ?? now;
        if (now - _screenGone >= ScreenGrace) return true;
        if (o.Streaming.Contains(Owner!)) { _ownerGone = null; return false; }
        if (o.Streaming.Count > 0) return true;
        _ownerGone ??= now;
        return now - _ownerGone >= HoldTime;
    }
}
