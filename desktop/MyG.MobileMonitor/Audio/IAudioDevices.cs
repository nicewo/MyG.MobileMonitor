namespace MyG.MobileMonitor.Audio;

/// <summary>Bağlı bir Windows ses çıkışı.</summary>
/// <param name="IsVirtual">Yazılım aygıtı; "Tablet ses cihazı" olarak seçilebilir.</param>
/// <param name="IsSilent">Hoparlöre ulaşmadığı bilinen sanal aygıt; varsayılan çıkış ona alınınca PC susar.</param>
public sealed record AudioOutput(string Id, string Name, bool IsVirtual, bool IsSilent)
{
    static readonly string[] SilentNames = ["Steam Streaming Speakers", "VB-Audio Virtual Cable", "Virtual Audio Driver"];

    /// <param name="enumerator">Aygıtı bulan veri yolu: HDAUDIO, USB, BTHENUM... Yazılım sürücülerinde ROOT.</param>
    public static AudioOutput Classify(string id, string name, string adapter, string enumerator)
    {
        // Diğer yazılım aygıtları (Voicemeeter, ses iyileştiriciler) sesi gerçek hoparlöre aktarabilir: listelenir ama sessiz sayılmaz
        bool silent = SilentNames.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase) || adapter.Contains(n, StringComparison.OrdinalIgnoreCase));
        return new(id, name, silent || enumerator.Equals("ROOT", StringComparison.OrdinalIgnoreCase), silent);
    }
}

/// <summary>Ses yönü değişiminin Windows'tan kullandığı işlemler. Aygıt yoksa hata atılmaz, null ya da false döner.</summary>
public interface IAudioDevices
{
    /// <summary>Şu an bağlı ve açık çıkışlar.</summary>
    IReadOnlyList<AudioOutput> GetOutputs();
    string? GetDefaultId();
    bool? GetMuted(string id);
    bool SetMuted(string id, bool muted);
    /// <summary>Varsayılanı <paramref name="from"/> olan rolleri <paramref name="to"/> aygıtına geçirir; diğer rollere (ör. ayrı iletişim aygıtı) dokunmaz.</summary>
    bool MoveDefault(string from, string to);
    /// <summary>Aygıtta duyulmayacak kadar kısık bir ton çalıp loopback yakalamada arar. null: ölçülemedi.</summary>
    bool? HearsTone(string id);
}
