using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Audio;

/// <summary>Windows Core Audio. Her çağrı kendi COM nesnelerini açıp bırakır; hangi iş parçacığından çağrıldığı fark etmez.</summary>
public sealed partial class WindowsAudioDevices : IAudioDevices
{
    const int Render = 0, Active = 1, Roles = 3, ClsCtxAll = 23;
    const int StreamLoopback = 0x20000, BufferSilent = 2;

    public IReadOnlyList<AudioOutput> GetOutputs() => Run<IReadOnlyList<AudioOutput>>([], (en, com) =>
    {
        var list = new List<AudioOutput>();
        if (en.EnumAudioEndpoints(Render, Active, out var all) < 0) return list;
        com.Add(all);
        if (all.GetCount(out int n) < 0) return list;
        for (int i = 0; i < n; i++)
        {
            if (all.Item(i, out var d) < 0) continue;
            com.Add(d);
            if (d.GetId(out var id) < 0 || d.OpenPropertyStore(0, out var props) < 0) continue;
            com.Add(props);
            list.Add(AudioOutput.Classify(id, Text(props, FriendlyName) ?? "Ses çıkışı", Text(props, AdapterName) ?? "", Text(props, EnumeratorName) ?? "", Number(props, FormFactor)));
        }
        return list;
    });

    public string? GetDefaultId() => Run<string?>(null, (en, com) => DefaultId(en, com, 0));

    static string? DefaultId(IMMDeviceEnumerator en, List<object> com, int role)
    {
        if (en.GetDefaultAudioEndpoint(Render, role, out var d) < 0) return null;
        com.Add(d);
        return d.GetId(out var id) < 0 ? null : id;
    }

    public bool? GetMuted(string id) => Run<bool?>(null, (en, com) => Open<IAudioEndpointVolume>(en, com, id) is { } v && v.GetMute(out bool m) >= 0 ? m : null);

    public bool SetMuted(string id, bool muted) => Run(false, (en, com) =>
    {
        var ctx = Guid.Empty;
        return Open<IAudioEndpointVolume>(en, com, id) is { } v && v.SetMute(muted, ref ctx) >= 0;
    });

    public bool MoveDefault(string from, string to) => Run(false, (en, com) =>
    {
        IPolicyConfig? policy = null;
        bool ok = true;
        for (int role = 0; role < Roles; role++)
        {
            if (DefaultId(en, com, role) != from) continue;
            if (policy is null) com.Add(policy = (IPolicyConfig)Create("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"));
            ok &= policy.SetDefaultEndpoint(to, role) >= 0;
        }
        return ok;
    });

    public bool SetDefault(string id) => Run(false, (en, com) =>
    {
        var policy = (IPolicyConfig)Create("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
        com.Add(policy);
        bool ok = true;
        for (int role = 0; role < Roles; role++) ok &= policy.SetDefaultEndpoint(id, role) >= 0;
        return ok;
    });

    // ---- Loopback ölçümü ----

    const double ToneAmplitude = 0.003;   // yaklaşık -50 dBFS
    const int WarmUpMs = 150, MeasureMs = 200;

    /// <summary>Yaklaşık 18 kHz'lik kısık tonun loopback'teki genliğini ölçer; o sırada çalan başka sesler sonucu bozmaz.</summary>
    public bool? HearsTone(string id) => Run<bool?>(null, (en, com) =>
    {
        if (Open<IAudioClient>(en, com, id) is not { } play || Open<IAudioClient>(en, com, id) is not { } record) return null;
        if (play.GetMixFormat(out var format) < 0) return null;
        try
        {
            int tag = (ushort)Marshal.ReadInt16(format), channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4), bits = Marshal.ReadInt16(format, 14);
            if (bits != 32 || tag is not (3 or 0xFFFE) || channels < 1) return null;   // Windows karıştırıcısı 32 bit float kullanır
            if (play.Initialize(0, 0, 1_000_000, 0, format, IntPtr.Zero) < 0 || record.Initialize(0, StreamLoopback, 2_000_000, 0, format, IntPtr.Zero) < 0) return null;
            if (Service<IAudioRenderClient>(play, com) is not { } render || Service<IAudioCaptureClient>(record, com) is not { } capture) return null;
            if (play.GetBufferSize(out int size) < 0 || record.Start() < 0) return null;
            try
            {
                return play.Start() < 0 ? null : Measure(play, render, capture, size, channels, rate) is { } amplitude ? amplitude >= ToneAmplitude * 0.2 : null;
            }
            finally { play.Stop(); record.Stop(); }
        }
        finally { Marshal.FreeCoTaskMem(format); }
    });

    /// <returns>Tonun yakalanan genliği; ton çalınamadıysa null.</returns>
    static double? Measure(IAudioClient play, IAudioRenderClient render, IAudioCaptureClient capture, int size, int channels, int rate)
    {
        double step = 2 * Math.PI * Math.Min(18000, rate * 0.4) / rate, re = 0, im = 0;
        long played = 0, heard = 0;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < WarmUpMs + MeasureMs)
        {
            if (play.GetCurrentPadding(out int padding) < 0) return null;
            if (size - padding is > 0 and var free)
            {
                if (render.GetBuffer(free, out var to) < 0) return null;
                var samples = new float[free * channels];
                for (int i = 0; i < free; i++, played++)
                    Array.Fill(samples, (float)(ToneAmplitude * Math.Sin(step * played)), i * channels, channels);
                Marshal.Copy(samples, 0, to, samples.Length);
                render.ReleaseBuffer(free, 0);
            }
            while (capture.GetNextPacketSize(out int next) >= 0 && next > 0)
            {
                if (capture.GetBuffer(out var from, out int frames, out int flags, IntPtr.Zero, IntPtr.Zero) < 0) return null;
                var samples = new float[frames * channels];
                if ((flags & BufferSilent) == 0) Marshal.Copy(from, samples, 0, samples.Length);
                capture.ReleaseBuffer(frames);
                if (clock.ElapsedMilliseconds < WarmUpMs) continue;
                for (int i = 0; i < frames; i++, heard++)
                {
                    re += samples[i * channels] * Math.Cos(step * heard);
                    im += samples[i * channels] * Math.Sin(step * heard);
                }
            }
            Thread.Sleep(5);
        }
        return heard == 0 ? 0 : 2 * Math.Sqrt(re * re + im * im) / heard;
    }

    // ---- COM ----

    static T Run<T>(T failed, Func<IMMDeviceEnumerator, List<object>, T> f)
    {
        var com = new List<object>();
        try
        {
            var en = (IMMDeviceEnumerator)Create("BCDE0395-E52F-467C-8E3D-C4579291692E");
            com.Add(en);
            return f(en, com);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { return failed; }   // ses hizmeti kapalı ya da aygıt o an çıkarıldı
        finally { for (int i = com.Count - 1; i >= 0; i--) Marshal.ReleaseComObject(com[i]); }
    }

    static object Create(string clsid) => Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid))!)!;

    /// <returns>Aygıt yoksa ya da takılı değilse null.</returns>
    static T? Open<T>(IMMDeviceEnumerator en, List<object> com, string id) where T : class
    {
        if (en.GetDevice(id, out var d) < 0) return null;
        com.Add(d);
        var iid = typeof(T).GUID;
        if (d.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var o) < 0) return null;
        com.Add(o);
        return (T)o;
    }

    static T? Service<T>(IAudioClient client, List<object> com) where T : class
    {
        var iid = typeof(T).GUID;
        if (client.GetService(ref iid, out var o) < 0) return null;
        com.Add(o);
        return (T)o;
    }

    static readonly Guid DeviceProps = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");
    static readonly PropertyKey FriendlyName = new(DeviceProps, 14), EnumeratorName = new(DeviceProps, 24), AdapterName = new(new("026E516E-B814-414B-83CD-856D6FEF4822"), 2);

    static string? Text(IPropertyStore props, PropertyKey key)
    {
        if (props.GetValue(ref key, out var v) < 0) return null;
        try { return v.Type == 31 ? Marshal.PtrToStringUni(v.Value) : null; }   // 31: VT_LPWSTR
        finally { PropVariantClear(ref v); }
    }

    static readonly PropertyKey FormFactor = new(new("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0);

    static int? Number(IPropertyStore props, PropertyKey key)
    {
        if (props.GetValue(ref key, out var v) < 0) return null;
        try { return v.Type == 19 ? unchecked((int)(long)v.Value) : null; }   // 19: VT_UI4
        finally { PropVariantClear(ref v); }
    }

    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey(Guid format, int id) { public Guid Format = format; public int Id = id; }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant { public short Type, Reserved1, Reserved2, Reserved3; public IntPtr Value, Extra; }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int Item(int i, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr pars, [MarshalAs(UnmanagedType.IUnknown)] out object itf);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore props);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetAt(int i, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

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

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int flags, long duration, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(int frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(int frames, int flags);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, IntPtr devicePosition, IntPtr qpcPosition);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }

    /// <summary>Belgelenmemiş; motordaki <c>PolicyConfig.h</c> ile aynı sıra. Yalnız SetDefaultEndpoint kullanılır.</summary>
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat(); void GetProcessingPeriod();
        void SetProcessingPeriod(); void GetShareMode(); void SetShareMode(); void GetPropertyValue(); void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
