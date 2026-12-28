using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Deck.Commands;

/// <summary>Bir programın bir ses çıkışındaki oturumu.</summary>
/// <param name="Key">Oturumun bu çalışmaya özgü kimliği.</param>
/// <param name="StableId">Programın bu çıkıştaki kalıcı kimliği; Windows susturmayı buna göre hatırlar, program yeniden açılınca aynı kalır.</param>
/// <param name="App">Uzantısız süreç adı ya da <see cref="AudioMixer.SystemId"/>.</param>
/// <param name="Volume">0-1.</param>
/// <param name="Peak">O anki ses tepesi, 0-1.</param>
public sealed record MixerSession(string Key, string StableId, string App, string Name, double Volume, bool Muted, double Peak, bool OnDefault = true);

/// <summary>Oturuma uygulanacak değişiklik; null olan alana dokunulmaz.</summary>
public sealed record SessionChange(double? Volume = null, bool? Muted = null);

public interface IAudioSessions
{
    /// <summary>Bütün etkin çıkışlardaki oturumları okur; <paramref name="change"/> null dışında bir şey döndürürse onu uygular.</summary>
    /// <returns>Oturumların değişiklikten sonraki hali. Etkin çıkış yoksa ya da ses hizmeti kapalıysa null.</returns>
    IReadOnlyList<MixerSession>? Update(Func<MixerSession, SessionChange?>? change = null);
}

/// <summary>Windows Ses Karıştırıcısı. Her çağrı kendi COM nesnelerini açıp bırakır.</summary>
public sealed class WindowsAudioSessions : IAudioSessions
{
    const int Render = 0, Active = 1, ClsCtxInproc = 1, Expired = 2;
    static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<MixerSession>? Update(Func<MixerSession, SessionChange?>? change = null)
    {
        var com = new List<object>();
        try
        {
            var en = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
            com.Add(en);
            string? main = null;
            if (en.GetDefaultAudioEndpoint(Render, 0, out var def) >= 0)
            {
                com.Add(def);
                if (def.GetId(out var id) >= 0) main = id;
            }
            if (en.EnumAudioEndpoints(Render, Active, out var all) < 0) return null;
            com.Add(all);
            if (all.GetCount(out int n) < 0 || n == 0) return null;
            var list = new List<MixerSession>();
            for (int i = 0; i < n; i++)
            {
                if (all.Item(i, out var d) < 0) continue;
                com.Add(d);
                ReadDevice(d, d.GetId(out var id) >= 0 && id == main, com, change, list);
            }
            return list;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { return null; }   // ses hizmeti kapalı ya da aygıt o an çıkarıldı
        finally { for (int i = com.Count - 1; i >= 0; i--) Marshal.ReleaseComObject(com[i]); }
    }

    static void ReadDevice(IMMDevice d, bool isDefault, List<object> com, Func<MixerSession, SessionChange?>? change, List<MixerSession> list)
    {
        var iid = typeof(IAudioSessionManager2).GUID;
        if (d.Activate(ref iid, ClsCtxInproc, IntPtr.Zero, out var mgr) < 0) return;
        com.Add(mgr);
        if (((IAudioSessionManager2)mgr).GetSessionEnumerator(out var sessions) < 0) return;
        com.Add(sessions);
        if (sessions.GetCount(out int n) < 0) return;
        for (int i = 0; i < n; i++)
        {
            if (sessions.GetSession(i, out var o) < 0) continue;
            com.Add(o);
            if (Read(o, isDefault) is not { } s) continue;
            if (change?.Invoke(s) is { } c) s = Apply((ISimpleAudioVolume)o, s, c);
            list.Add(s);
        }
    }

    static MixerSession? Read(object o, bool isDefault)
    {
        var c = (IAudioSessionControl2)o;
        var v = (ISimpleAudioVolume)o;
        if (c.GetState(out int state) < 0 || state == Expired) return null;
        if (c.GetSessionInstanceIdentifier(out var key) < 0 || c.GetSessionIdentifier(out var stable) < 0) return null;
        if (v.GetMasterVolume(out float level) < 0 || v.GetMute(out bool muted) < 0) return null;
        string app, name;
        if (c.IsSystemSoundsSession() == 0) (app, name) = (AudioMixer.SystemId, "Sistem sesleri");
        else
        {
            // Kendi sesimiz (hoparlör ölçüm tonu) kullanıcının uygulaması değildir; "yalnız bunu duy" ölçümü bozmasın
            if (c.GetProcessId(out uint pid) < 0 || pid == 0 || pid == Environment.ProcessId) return null;
            try { using var p = Process.GetProcessById((int)pid); app = p.ProcessName; }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }   // süreç kapandı
            name = Names.GetOrAdd(app, _ => FriendlyName((int)pid, app));
        }
        double peak = o is IAudioMeterInformation m && m.GetPeakValue(out float p2) >= 0 ? p2 : 0;
        return new(key, stable, app, name, level, muted, peak, isDefault);
    }

    static MixerSession Apply(ISimpleAudioVolume v, MixerSession s, SessionChange c)
    {
        var ctx = Guid.Empty;
        if (c.Volume is { } level && v.SetMasterVolume((float)level, ref ctx) >= 0) s = s with { Volume = level };
        if (c.Muted is { } muted && v.SetMute(muted, ref ctx) >= 0) s = s with { Muted = muted };
        return s;
    }

    static string FriendlyName(int pid, string fallback)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            var s = p.MainModule?.FileVersionInfo.FileDescription;
            return string.IsNullOrWhiteSpace(s) ? fallback : s.Length > 40 ? s[..40] : s;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException) { return fallback; }
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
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
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr props);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr id, int flags, out IntPtr c);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr id, int flags, out IntPtr v);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr s);
        [PreserveSig] int SetDisplayName(IntPtr s, IntPtr ctx);
        [PreserveSig] int GetIconPath(out IntPtr s);
        [PreserveSig] int SetIconPath(IntPtr s, IntPtr ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(IntPtr g, IntPtr ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string s);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string s);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float peak); }
}
