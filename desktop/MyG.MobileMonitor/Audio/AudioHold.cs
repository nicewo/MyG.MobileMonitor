using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Screens;

namespace MyG.MobileMonitor.Audio;

/// <summary>
/// Ses seçiminin ömrü (saf durum makinesi). Bütün tabletler koparsa PC sesi <see cref="Grace"/> sonunda geri gelir ama seçim
/// <see cref="MirrorHold.HoldTime"/> kadar hatırlanır; tablet dönünce aynı sesle sürer. Yayın biterse seçim hemen silinir.
/// </summary>
public sealed class AudioHold(TimeProvider time)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    DateTimeOffset? _gone;

    public SessionAudio Mode { get; private set; } = SessionAudio.Both;

    /// <summary>Son dinleyen tablet ne kadardır yok; dinleyen varsa sıfır.</summary>
    public TimeSpan AwayFor => _gone is { } g ? time.GetUtcNow() - g : TimeSpan.Zero;

    public void Set(SessionAudio mode)
    {
        Mode = mode;
        _gone = null;
    }

    /// <param name="alive">Motorda yayın oturumu sürüyor (kopan tabletin oturumu da sürer).</param>
    /// <param name="streaming">En az bir tablet şu an yayın alıyor.</param>
    /// <returns>PC hoparlörü şu an susturulmuş olmalı mı.</returns>
    public bool Update(bool alive, bool streaming)
    {
        if (!alive) { Set(SessionAudio.Both); return false; }
        if (streaming) { _gone = null; return Mode == SessionAudio.Tablet; }
        var now = time.GetUtcNow();
        _gone ??= now;
        if (now - _gone >= MirrorHold.HoldTime) Mode = SessionAudio.Both;
        return Mode == SessionAudio.Tablet && now - _gone < Grace;
    }
}
