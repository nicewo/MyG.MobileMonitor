using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Deck.Commands;

/// <summary>Uygulama bazlı ses (Windows Ses Karıştırıcısı). Aynı programın oturumları tek satırda toplanır.</summary>
public static class AudioMixer
{
    public sealed record App(string Id, string Name, int Volume, bool Muted);

    const string SystemId = "system";
    static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    /// <returns>Varsayılan hoparlör yoksa null.</returns>
    public static IReadOnlyList<App>? List()
    {
        var map = new SortedDictionary<string, App>(StringComparer.OrdinalIgnoreCase);
        bool ok = ForEach((id, name, v) =>
        {
            if (v.GetMasterVolume(out float level) == 0 && v.GetMute(out bool muted) == 0) map.TryAdd(id, new App(id, name(), (int)Math.Round(level * 100), muted));
        });
        return ok ? map.Values.OrderBy(a => a.Id == SystemId).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList() : null;
    }

    public static void SetVolume(string app, double percent) => Change(app, v =>
    {
        var ctx = Guid.Empty;
        v.SetMasterVolume((float)(Math.Clamp(percent, 0, 100) / 100), ref ctx);
        if (percent > 0) v.SetMute(false, ref ctx);
    });

    public static void ToggleMute(string app)
    {
        bool target = List()?.FirstOrDefault(a => a.Id.Equals(app, StringComparison.OrdinalIgnoreCase)) is not { Muted: true };
        Change(app, v => { var ctx = Guid.Empty; v.SetMute(target, ref ctx); });
    }

    static void Change(string app, Action<ISimpleAudioVolume> f)
    {
        bool found = false;
        ForEach((id, _, v) => { if (id.Equals(app, StringComparison.OrdinalIgnoreCase)) { found = true; f(v); } });
        if (!found) throw new InvalidOperationException("Bu uygulama artık ses kullanmıyor.");
    }

    static bool ForEach(Action<string, Func<string>, ISimpleAudioVolume> f)
    {
        object? en = null, dev = null, mgr = null, list = null;
        try
        {
            en = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
            if (((IMMDeviceEnumerator)en).GetDefaultAudioEndpoint(0, 0, out var d) != 0) return false;
            dev = d;
            var iid = typeof(IAudioSessionManager2).GUID;
            if (d.Activate(ref iid, 1, IntPtr.Zero, out mgr) != 0) return false;
            if (((IAudioSessionManager2)mgr).GetSessionEnumerator(out var sessions) != 0) return false;
            list = sessions;
            if (sessions.GetCount(out int n) != 0) return false;
            for (int i = 0; i < n; i++)
            {
                if (sessions.GetSession(i, out var o) != 0) continue;
                try
                {
                    var c = (IAudioSessionControl2)o;
                    if (c.GetState(out int state) != 0 || state == 2) continue;   // 2: süresi dolmuş
                    if (c.IsSystemSoundsSession() == 0) { f(SystemId, () => "Sistem sesleri", (ISimpleAudioVolume)o); continue; }
                    if (c.GetProcessId(out uint pid) != 0 || pid == 0) continue;
                    string id;
                    try { using var p = Process.GetProcessById((int)pid); id = p.ProcessName; } catch (ArgumentException) { continue; }
                    f(id, () => Names.GetOrAdd(id, _ => FriendlyName((int)pid, id)), (ISimpleAudioVolume)o);
                }
                finally { Marshal.ReleaseComObject(o); }
            }
            return true;
        }
        finally { foreach (var o in new[] { list, mgr, dev, en }) if (o is not null) Marshal.ReleaseComObject(o); }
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
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr pars, [MarshalAs(UnmanagedType.IUnknown)] out object itf); }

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
        [PreserveSig] int GetSessionIdentifier(out IntPtr s);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s);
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
}
