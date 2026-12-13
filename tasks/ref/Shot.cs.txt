using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MYG.Screenshots;

/// <summary>
/// Uygulamanın ana penceresini HİÇ göstermeden içeriğini PNG'ye çizer.
/// Asıl pencere açılmadığı için ContentRendered / Activated / Closing kodları (ağ temizliği, port taraması,
/// güncelleme denetimi, ayar kaydı vb.) çalışmaz; yalnızca arayüz demo veriyle çizilir.
/// </summary>
internal static class Shot
{
    public const double Scale = 2; // 2x: yüksek çözünürlüklü ekranlarda da net görünsün

    /// <summary>
    /// XAML'deki "Assets/..." gibi göreli kaynak yolları bu aracın değil uygulamanın derlemesinden çözülsün.
    /// Application.ResourceAssembly WPF içinde erkenden giriş derlemesine sabitlendiği için alan doğrudan ayarlanır.
    /// </summary>
    public static void UseResourcesOf(System.Reflection.Assembly appAssembly)
    {
        var field = typeof(Application).GetField("_resourceAssembly",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Application._resourceAssembly bulunamadı");
        field.SetValue(null, appAssembly);
    }

    /// <summary>
    /// WPF, Application nesnesi oluşturulurken açılış olayını (OnStartup) kuyruğa koyar ve ilk fırsatta çalıştırır;
    /// uygulamanın gerçek açılışı (gerçek pencere, ağ/port işleri, ayar/kurulum pencereleri) böylece tetiklenirdi.
    /// Bu çağrı o kuyruk işini, WPF'in kendi "kapanıyor" denetimiyle boşa düşürür. App oluşturulduktan hemen sonra çağrılmalı.
    /// </summary>
    public static void SkipAppStartup()
    {
        var flag = typeof(Application).GetProperty("IsShuttingDown",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Application.IsShuttingDown bulunamadı");
        flag.SetValue(null, true);
        Pump(100);
        flag.SetValue(null, false);
        // Application.Run çağrılmadığı için WPF bağlamı kurulmaz; await sonrası arayüz iş parçacığında devam etsin
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
    }

    /// <summary>
    /// Araç takılırsa (ör. uygulama görünmeyen bir MessageBox açtıysa) verilen sürede açık pencerelerin başlık ve
    /// yazılarını konsola döker ve programı kapatır; böylece ekranda bekleyen pencere kalmaz.
    /// </summary>
    public static void Watchdog(int seconds)
    {
        var pid = Environment.ProcessId;
        var thread = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            Console.Error.WriteLine($"ZAMAN AŞIMI ({seconds} sn). Açık pencereler:");
            Native.EnumWindows((hwnd, _) =>
            {
                Native.GetWindowThreadProcessId(hwnd, out var owner);
                if (owner == pid && Native.IsWindowVisible(hwnd))
                {
                    Console.Error.WriteLine($"  [{Native.Text(hwnd)}]");
                    Native.EnumChildWindows(hwnd, (child, _) =>
                    {
                        var text = Native.Text(child);
                        if (text.Length > 0) Console.Error.WriteLine($"     {text}");
                        return true;
                    }, IntPtr.Zero);
                }
                return true;
            }, IntPtr.Zero);
            Environment.Exit(2);
        }) { IsBackground = true };
        thread.Start();
    }

    /// <summary>Dispatcher kuyruğunu verilen süre boyunca işler (yerleşim, bağlama, şablon üretimi).</summary>
    public static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Pencerenin içeriğini ve kaynaklarını ekran dışındaki kendi penceremize taşır.</summary>
    public static Window Adopt(Window source, double width, double height)
    {
        var content = (UIElement)source.Content;
        var resources = source.Resources;
        var dataContext = source.DataContext;
        source.Content = null;
        source.Resources = [];

        var frame = new Border { Background = source.Background, Child = content };
        var host = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
            Width = width,
            Height = height,
            Resources = resources,
            DataContext = dataContext,
            FontFamily = source.FontFamily,
            FontSize = source.FontSize,
            Foreground = source.Foreground,
            Background = source.Background,
            UseLayoutRounding = true,
            Content = frame,
        };
        // 2x çizimde yazılar bulanık olmasın
        TextOptions.SetTextFormattingMode(host, TextFormattingMode.Ideal);
        TextOptions.SetTextFormattingMode(content, TextFormattingMode.Ideal);
        host.Show();
        Pump(400);
        return host;
    }

    /// <summary>Ekran dışında açılmış gerçek bir pencerenin istemci alanını kaydeder.</summary>
    public static void SaveWindow(Window window, string path)
    {
        Pump(500);
        window.UpdateLayout();
        Write((FrameworkElement)VisualTreeHelper.GetChild(window, 0), path);
    }

    public static void Save(Window host, string path)
    {
        Pump(500);
        host.UpdateLayout();
        Write((FrameworkElement)host.Content, path);
    }

    private static void Write(FrameworkElement element, string path)
    {
        var bitmap = new RenderTargetBitmap(
            (int)Math.Round(element.ActualWidth * Scale), (int)Math.Round(element.ActualHeight * Scale),
            96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var file = File.Create(path))
        {
            encoder.Save(file);
        }
        Console.WriteLine($"OK  {path}  ({bitmap.PixelWidth}x{bitmap.PixelHeight})");
    }
}

#pragma warning disable SYSLIB1054, CA1838 // basit tanı amaçlı P/Invoke
internal static class Native
{
    public delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int processId);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int max);

    public static string Text(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(1024);
        _ = GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }
}
#pragma warning restore SYSLIB1054, CA1838
