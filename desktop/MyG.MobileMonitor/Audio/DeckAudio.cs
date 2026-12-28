using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Audio;

/// <summary>Deck'teki ses çıkışı listesinin "Tablet" satırı.</summary>
/// <param name="Name">Gerçekte ne olacağını yazar: PC susturulamıyorsa "Tablet + PC".</param>
/// <param name="Device">Sesi alan cihazın kimliği; seçili değilse null.</param>
public sealed record DeckTabletOutput(string Name, bool Selected, string? Device = null, string? DeviceName = null);

/// <summary>Tabletin açık ses oturumu.</summary>
public interface IDeckAudioSession
{
    /// <summary>Oturumu PC bitirir; tablet nedeni görür ve kendiliğinden yeniden bağlanmaz.</summary>
    Task CloseAsync(string reason);
}

/// <summary>Deck modunda PC sesinin tablete verilmesi. Seçim ve oturum ayrıdır: ses yalnız seçili cihazın oturumuna gider.</summary>
public interface IDeckAudio
{
    /// <summary>Ses şu an bir Deck tabletinde (ya da tablet kısa süreli koptu ve ses hâlâ onun).</summary>
    bool DeckActive { get; }
    /// <summary>null: şu an seçilemez (bir tablet yayın alıyor, ses o yoldan gidiyor).</summary>
    DeckTabletOutput? TabletRow();
    /// <summary>Sesi bu cihaza verir. Olmazsa kullanıcıya gösterilecek mesajla <see cref="InvalidOperationException"/> atar.</summary>
    Task SelectAsync(string deviceId, string deviceName);
    /// <summary>PC'nin bir çıkışı seçildi: ses PC'ye döner.</summary>
    Task ReleaseAsync();
    /// <returns>false: cihaz seçili değil, oturum kapatılmalı.</returns>
    Task<bool> AttachAsync(string deviceId, IDeckAudioSession session);
    /// <param name="ended">true: tablet bilerek kapattı, ses hemen döner. false: koptu, <see cref="AudioHold"/> süreleri işler.</param>
    Task DetachAsync(IDeckAudioSession session, bool ended);
}

/// <summary>PC sesini 10 ms'lik parçalar halinde verir.</summary>
public interface ILoopbackCapture
{
    /// <summary>İptal edilene kadar döner. Boş dizi: ses durdu, yeni parça gelene kadar sessizlik var.</summary>
    void Capture(Action<byte[]> emit, CancellationToken ct);
}

/// <summary>Yakalanan PCM'i (48 kHz, stereo, 16 bit) 10 ms'lik parçalara böler; sessizlik sürünce parça üretmez, bir kez boş dizi verir.</summary>
public sealed class LoopbackFeed(Action<byte[]> emit)
{
    public const int Rate = 48000, FrameBytes = 4, ChunkBytes = Rate / 100 * FrameBytes;
    /// <summary>Kısa duraklamalarda akış kesilmesin: 300 ms.</summary>
    public const int HangoverChunks = 30;

    readonly byte[] _part = new byte[ChunkBytes];
    int _filled, _silent;
    bool _open;

    public void Write(ReadOnlySpan<byte> pcm)
    {
        while (pcm.Length > 0)
        {
            int n = Math.Min(pcm.Length, ChunkBytes - _filled);
            pcm[..n].CopyTo(_part.AsSpan(_filled));
            pcm = pcm[n..];
            _filled += n;
            if (_filled < ChunkBytes) return;
            _filled = 0;
            Push();
        }
    }

    void Push()
    {
        bool silent = IsSilent(_part);
        if (silent && !_open) return;
        _silent = silent ? _silent + 1 : 0;
        if (_silent > HangoverChunks) { Pause(); return; }
        _open = true;
        emit(_part.ToArray());
    }

    /// <summary>Yakalama veri vermiyor (hiçbir program ses çalmıyor) ya da aygıt değişiyor.</summary>
    public void Pause()
    {
        _filled = _silent = 0;
        if (!_open) return;
        _open = false;
        emit([]);
    }

    /// <summary>Örnek dönüşümünün eklediği ±1'lik gürültü de sessizlik sayılır.</summary>
    static bool IsSilent(ReadOnlySpan<byte> chunk)
    {
        foreach (short s in MemoryMarshal.Cast<byte, short>(chunk))
            if (s is > 1 or < -1) return false;
        return true;
    }
}

/// <summary>Varsayılan çıkışı (ya da "Tablet ses cihazı"nı) yakalar; çıkış değişince yenisine geçer.</summary>
public sealed class LoopbackCapture(WindowsAudioDevices devices, Func<string?> dedicated) : ILoopbackCapture
{
    public void Capture(Action<byte[]> emit, CancellationToken ct)
    {
        var feed = new LoopbackFeed(emit);
        while (!ct.IsCancellationRequested)
        {
            if (Target() is { } id) devices.CaptureLoopback(id, feed, () => ct.IsCancellationRequested || Target() != id);
            feed.Pause();
            ct.WaitHandle.WaitOne(100);   // aygıt değişti, yok ya da açılamadı
        }
    }

    string? Target() => dedicated() ?? devices.GetDefaultId();
}
