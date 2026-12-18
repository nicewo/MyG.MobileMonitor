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
    readonly TextBlock _text;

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

        _text = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Semibold"),
            FontSize = 13,
            Foreground = Brushes.White,
            Margin = new Thickness(4, 0, 4, 0),
            // Arka plan yok; açık/koyu duvar kâğıdında okunsun diye sadece hafif gölge
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 0, Opacity = 0.95 },
        };
        Content = _text;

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

    public void SetReading(ChargeReading r)
    {
        _text.Text = r.IsFull
            ? $"⚡ Dolu  %{r.Percent}"
            : string.Format(new System.Globalization.CultureInfo("tr-TR"), "⚡ {0:0.0} W  %{1}", r.Watts, r.Percent);
        if (!IsVisible) Show();
        Topmost = true;
        Reposition();
    }

    void Reposition()
    {
        // Çalışma alanının sağ alt köşesi = görev çubuğu alttaysa saatin hemen üstü
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth - 6;
        Top = wa.Bottom - ActualHeight - 2;
    }

    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
