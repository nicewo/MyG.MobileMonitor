using System.Runtime.InteropServices;
using System.Text;

namespace MyG.MobileMonitor.Screens;

/// <summary>Windows ekranları ve pencereleri (testlerde sahtesi kullanılır). Ekran düzeni değiştirilmez.</summary>
public interface IDesktop
{
    IReadOnlyList<ScreenArea> GetScreens();
    /// <summary>Kaynak ekrandaki görünür pencereleri taşır, imleç oradaysa onu da alır.</summary>
    IReadOnlyList<MovedWindow> MoveWindows(ScreenArea from, ScreenArea to);
    /// <summary>Hâlâ açık olan ve kullanıcının yerini değiştirmediği pencereleri geri koyar.</summary>
    void RestoreWindows(IReadOnlyList<MovedWindow> windows, ScreenArea to);
}

public sealed class DesktopScreens(Action<string>? log = null) : IDesktop
{
    public IReadOnlyList<ScreenArea> GetScreens()
    {
        var list = new List<ScreenArea>();
        EnumDisplayMonitors(0, 0, (nint h, nint _, ref Rect _, nint _) =>
        {
            var m = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
            if (GetMonitorInfoW(h, ref m))
                list.Add(new(m.Device, m.Monitor.ToPixels(), m.Work.ToPixels(), (m.Flags & 1) != 0, GetDpiForMonitor(h, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1));
            return true;
        }, 0);
        return list;
    }

    public IReadOnlyList<MovedWindow> MoveWindows(ScreenArea from, ScreenArea to)
    {
        var moved = new List<MovedWindow>();
        var foreground = GetForegroundWindow();
        foreach (var h in VisibleWindows())
        {
            if (Placement(h) is not { } now || !from.Bounds.Contains(now.Rect.X + now.Rect.Width / 2, now.Rect.Y + now.Rect.Height / 2)) continue;
            // Tam ekran (oyun, video): boyutunu kendi yönetir, zorlanırsa bozulur
            if (!now.Maximized && now.Rect.X <= from.Bounds.X && now.Rect.Y <= from.Bounds.Y && now.Rect.Right >= from.Bounds.Right && now.Rect.Bottom >= from.Bounds.Bottom) continue;
            // Ekranı kaplayan pencerenin eski yeri, küçültülünce alacağı yerdir
            var original = now.Maximized ? NormalRect(h) ?? from.Work : now.Rect;
            if (!from.Bounds.Contains(original.X + original.Width / 2, original.Y + original.Height / 2)) original = from.Work;   // eski yeri başka ekrandaydı
            if (!Put(h, WindowLayout.Place(original, from, to), now.Maximized)) continue;
            if (Placement(h) is not { } after || GetWindowThreadProcessId(h, out uint pid) == 0) continue;
            moved.Add(new(h, pid, original, now.Maximized, from, after.Rect));
        }
        if (foreground != 0) SetForegroundWindow(foreground);
        if (GetCursorPos(out var c) && WindowLayout.MoveCursor(c.X, c.Y, from.Bounds, to.Bounds) is { } p) SetCursorPos(p.X, p.Y);
        log?.Invoke($"Ekran: {moved.Count} pencere {to.Id} ekranına taşındı.");
        return moved;
    }

    public void RestoreWindows(IReadOnlyList<MovedWindow> windows, ScreenArea to)
    {
        int count = 0;
        var foreground = GetForegroundWindow();
        foreach (var w in windows)
        {
            // Tutamaç yeniden kullanılmış olabilir: süreç de aynı olmalı
            if (GetWindowThreadProcessId(w.Handle, out uint pid) == 0 || pid != w.ProcessId || IsHungAppWindow(w.Handle)) continue;
            var now = Placement(w.Handle);
            if (WindowLayout.IsUntouched(w, now?.Rect, now?.Maximized == true) && Put(w.Handle, WindowLayout.Back(w, to), w.Maximized)) count++;
        }
        if (foreground != 0) SetForegroundWindow(foreground);
        log?.Invoke($"Ekran: {count}/{windows.Count} pencere ek ekrana geri kondu.");
    }

    /// <summary>Üstten alta kullanıcı pencereleri: görünür, simge durumunda değil, araç/kabuk penceresi değil, yanıt veriyor.</summary>
    static List<nint> VisibleWindows()
    {
        var list = new List<nint>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h) || IsHungAppWindow(h)) return true;
            if (((long)GetWindowLongPtrW(h, GwlExStyle) & (WsExToolWindow | WsExNoActivate)) != 0) return true;
            if (DwmGetWindowAttribute(h, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            var name = new StringBuilder(64);
            _ = GetClassNameW(h, name, name.Capacity);
            if (name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) list.Add(h);
            return true;
        }, 0);
        return list;
    }

    static (PixelRect Rect, bool Maximized)? Placement(nint h) =>
        IsWindow(h) && !IsIconic(h) && GetWindowRect(h, out var r) && r.Right > r.Left && r.Bottom > r.Top ? (r.ToPixels(), IsZoomed(h)) : null;

    /// <summary>Kaplanmış pencerenin normal yeri. Windows bunu bulunduğu ekranın çalışma alanına göreli verir (görev çubuğu solda/üstteyse kayar).</summary>
    static PixelRect? NormalRect(nint h)
    {
        var p = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        if (!GetWindowPlacement(h, ref p) || p.Normal.Right <= p.Normal.Left || p.Normal.Bottom <= p.Normal.Top) return null;
        var m = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
        var r = p.Normal.ToPixels();
        return GetMonitorInfoW(MonitorFromWindow(h, 2), ref m) ? r with { X = r.X + m.Work.Left - m.Monitor.Left, Y = r.Y + m.Work.Top - m.Monitor.Top } : r;
    }

    /// <returns>false: pencere taşınamadı (ör. daha yüksek yetkili süreç).</returns>
    static bool Put(nint h, PixelRect r, bool maximized)
    {
        const uint flags = 0x0004 | 0x0010;   // SWP_NOZORDER | SWP_NOACTIVATE
        if (maximized) ShowWindow(h, 4);      // SW_SHOWNOACTIVATE: kaplanmış pencere önce normale döner
        bool ok = SetWindowPos(h, 0, r.X, r.Y, r.Width, r.Height, flags);
        // Ekranların ölçeği farklıysa pencere WM_DPICHANGED ile kendini yeniden boyutlandırır; ikinci çağrı istenen yeri kesinleştirir
        if (ok) SetWindowPos(h, 0, r.X, r.Y, r.Width, r.Height, flags);
        if (maximized) ShowWindow(h, 3);      // SW_MAXIMIZE: bulunduğu ekranı kaplar
        return ok;
    }

    const int GwlExStyle = -20, DwmwaCloaked = 14;
    const long WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly PixelRect ToPixels() => new(Left, Top, Right - Left, Bottom - Top);
    }
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct WindowPlacement { public int Length, Flags, ShowCmd; public Point Min, Max; public Rect Normal; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    delegate bool MonitorProc(nint monitor, nint hdc, ref Rect rect, nint data);
    delegate bool WindowProc(nint hwnd, nint data);

    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorProc proc, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc proc, nint data);
    [DllImport("user32.dll")] static extern bool IsWindow(nint h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint h);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(nint h);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint h, StringBuilder name, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(nint h, ref WindowPlacement p);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, int attribute, out int value, int size);
}
