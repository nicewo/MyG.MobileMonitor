using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Deck.Commands;

/// <summary>Varsayılan hoparlör ve mikrofonun ses düzeyi/sessiz durumu (Windows Core Audio). Aygıt yoksa null döner.</summary>
public static class AudioEndpoint
{
    public sealed record State(double Volume, bool Muted);

    public static State? Speaker() => Read(0);
    public static State? Microphone() => Read(1);

    public static void SetSpeakerVolume(double percent) => Use(0, v =>
    {
        var ctx = Guid.Empty;
        Marshal.ThrowExceptionForHR(v.SetMasterVolumeLevelScalar((float)(Math.Clamp(percent, 0, 100) / 100), ref ctx));
        if (percent > 0) Marshal.ThrowExceptionForHR(v.SetMute(false, ref ctx));
        return true;
    });

    public static bool ToggleSpeakerMute() => Toggle(0);
    public static bool ToggleMicrophoneMute() => Toggle(1);

    static bool Toggle(int flow) => Use(flow, v =>
    {
        var ctx = Guid.Empty;
        Marshal.ThrowExceptionForHR(v.GetMute(out bool m));
        Marshal.ThrowExceptionForHR(v.SetMute(!m, ref ctx));
        return true;
    });

    static State? Read(int flow)
    {
        State? s = null;
        Use(flow, v =>
        {
            if (v.GetMasterVolumeLevelScalar(out float level) == 0 && v.GetMute(out bool m) == 0) s = new State(Math.Round(level * 100), m);
            return true;
        });
        return s;
    }

    /// <returns>Aygıt yoksa false.</returns>
    static bool Use(int flow, Func<IAudioEndpointVolume, bool> f)
    {
        object? en = null, dev = null, vol = null;
        try
        {
            en = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
            if (((IMMDeviceEnumerator)en).GetDefaultAudioEndpoint(flow, 0, out var d) != 0) return false;
            dev = d;
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (d.Activate(ref iid, 1, IntPtr.Zero, out vol) != 0) return false;
            return f((IAudioEndpointVolume)vol);
        }
        finally { foreach (var o in new[] { vol, dev, en }) if (o is not null) Marshal.ReleaseComObject(o); }
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr pars, [MarshalAs(UnmanagedType.IUnknown)] out object itf); }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr n);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
        [PreserveSig] int GetChannelCount(out uint n);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
