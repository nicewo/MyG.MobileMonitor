using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor;

/// <summary>
/// Masaüstünde, görev çubuğundaki saatin hemen üstünde arka plansız şarj yazısı.
/// Tıklamaları geçirir, odak almaz, görev çubuğunda/Alt+Tab'da görünmez.
/// </summary>
public sealed class ChargeOverlayWindow : Window
{
    readonly StackPanel _lines;
    static readonly System.Globalization.CultureInfo Tr = new("tr-TR");
    static readonly Brush Orange = new SolidColorBrush(Color.FromRgb(0xFF, 0xA5, 0x3A));
    static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x5A));

    public ChargeOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // (0,0) her zaman birincil ekranda: pencere orada doğar, ekranlar arası DPI geçişi olmaz.
        // Ekran dışı bir konum (ör. -10000) Windows'ta en yakın ekrana, yani soldaki tablete düşüyordu.
        Left = 0; Top = 0; Opacity = 0;

        _lines = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        Content = _lines;

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLong(h, GWL_EXSTYLE);
            SetWindowLong(h, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        };
        SizeChanged += (_, _) => Reposition();
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.WorkArea)) Dispatcher.BeginInvoke(Reposition);
        };
    }

    /// <summary>Her cihaz için bir satır: ad, durum, güç, pil yüzdesi.</summary>
    /// <summary>"  ·  SDP 0,45 A": tabletin portu nasıl tanıdığı ve kendine koyduğu giriş sınırı.</summary>
    static string PortText(ChargeReading r)
    {
        var amp = r.InputmA > 0 ? string.Format(Tr, " {0:0.00} A", r.InputmA / 1000.0) : "";
        var port = r.Port == "-" ? "" : r.Port;
        return port.Length + amp.Length == 0 ? "" : "  ·  " + (port + amp).Trim();
    }

    public void SetReadings(IReadOnlyList<ChargeReading> list)
    {
        _lines.Children.Clear();
        foreach (var r in list)
        {
            string state; Brush color = Brushes.White;
            if (r.IsFull) state = "⚡ Dolu";
            else if (r.IsCharging) state = string.Format(Tr, "⚡ {0:0.0} W", r.Watts);
            else if (r.IsHolding) state = "🔌 USB'den besleniyor";
            else { state = string.Format(Tr, "▼ {0:0.0} W", r.Watts); color = Orange; }
            if (!r.IsCharging && !r.IsFull && r.Percent < 15) color = Red;

            _lines.Children.Add(new TextBlock
            {
                Text = $"{r.Model}  {state}  %{r.Percent}{PortText(r)}",
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 13,
                Foreground = color,
                TextAlignment = TextAlignment.Right,
                Margin = new Thickness(4, 0, 4, 0),
                // Arka plan yok; açık/koyu duvar kâğıdında okunsun diye sadece hafif gölge
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 0, Opacity = 0.95 },
            });
        }
        if (!IsVisible) Show();
        Reposition();
    }

    /// <summary>
    /// Ana ekrandaki görev çubuğunun (Shell_TrayWnd) sağ üst köşesine, yani saatin hemen üstüne yerleşir.
    /// Fiziksel piksel ile çalışır; farklı DPI'lı ek ekranlar (tablet) konumu kaydırmaz.
    /// </summary>
    void Reposition()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero || !GetWindowRect(h, out var w)) return;
        int width = w.Right - w.Left, height = w.Bottom - w.Top;

        int right, bottom;
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && GetWindowRect(tray, out var t) && (t.Right - t.Left) > (t.Bottom - t.Top) && t.Top > 0)
        {
            // Görev çubuğu altta: sağ kenarına hizala, üst kenarının hemen üstüne koy
            right = t.Right; bottom = t.Top;
        }
        else
        {
            // Görev çubuğu yanda/üstte ya da gizli: ana ekranın çalışma alanının sağ altı
            var mon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(mon, ref mi)) return;
            right = mi.rcWork.Right; bottom = mi.rcWork.Bottom;
        }
        SetWindowPos(h, HWND_TOPMOST, right - width - 8, bottom - height - 2, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        Opacity = 1;
        try
        {
            GetWindowRect(h, out var after);
            File.WriteAllText(Path.Combine(AppSettings.DataDir, "sarj-gostergesi.log"),
                $"{DateTime.Now:HH:mm:ss} hedef={right - width - 8},{bottom - height - 2} pencere={after.Left},{after.Top}-{after.Right},{after.Bottom} tray={(tray != IntPtr.Zero)}");
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    static readonly IntPtr HWND_TOPMOST = new(-1);
    const uint SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10;
    const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
