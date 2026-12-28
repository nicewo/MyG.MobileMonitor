using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Audio;

public sealed partial class WindowsAudioDevices
{
    // LOOPBACK | AUTOCONVERTPCM | SRC_DEFAULT_QUALITY: Windows sesi istenen biçime kendisi çevirir (motor da böyle yakalar)
    const int LoopbackConverted = unchecked((int)0x88020000);
    const int IdleMs = 60, CheckMs = 250;

    /// <summary>Aygıtın çaldığını 48 kHz stereo 16 bit okur; aygıt kaybolunca ya da <paramref name="stop"/> true dönünce biter.</summary>
    public void CaptureLoopback(string id, LoopbackFeed feed, Func<bool> stop) => Run(false, (en, com) =>
    {
        if (Open<IAudioClient>(en, com, id) is not { } client) return false;
        var format = Marshal.AllocCoTaskMem(18);   // WAVEFORMATEX
        try
        {
            Marshal.WriteInt16(format, 0, 1);
            Marshal.WriteInt16(format, 2, 2);
            Marshal.WriteInt32(format, 4, LoopbackFeed.Rate);
            Marshal.WriteInt32(format, 8, LoopbackFeed.Rate * LoopbackFeed.FrameBytes);
            Marshal.WriteInt16(format, 12, LoopbackFeed.FrameBytes);
            Marshal.WriteInt16(format, 14, 16);
            Marshal.WriteInt16(format, 16, 0);
            if (client.Initialize(0, LoopbackConverted, 1_000_000, 0, format, IntPtr.Zero) < 0) return false;
        }
        finally { Marshal.FreeCoTaskMem(format); }
        if (Service<IAudioCaptureClient>(client, com) is not { } capture || client.Start() < 0) return false;
        try
        {
            var data = new byte[LoopbackFeed.ChunkBytes * 4];
            long heard = Environment.TickCount64, looked = heard;
            while (true)
            {
                while (true)
                {
                    if (capture.GetNextPacketSize(out int next) < 0) return false;   // aygıt çıkarıldı
                    if (next == 0) break;
                    if (capture.GetBuffer(out var from, out int frames, out int flags, IntPtr.Zero, IntPtr.Zero) < 0) return false;
                    int bytes = frames * LoopbackFeed.FrameBytes;
                    if (data.Length < bytes) data = new byte[bytes];
                    if ((flags & BufferSilent) != 0) Array.Clear(data, 0, bytes);
                    else Marshal.Copy(from, data, 0, bytes);
                    capture.ReleaseBuffer(frames);
                    feed.Write(data.AsSpan(0, bytes));
                    heard = Environment.TickCount64;
                }
                long now = Environment.TickCount64;
                if (now - heard > IdleMs) feed.Pause();
                if (now - looked >= CheckMs)
                {
                    looked = now;
                    if (stop()) return true;
                }
                Thread.Sleep(5);
            }
        }
        finally { client.Stop(); }
    });
}
