using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MyG.MobileMonitor;
using MyG.MobileMonitor.Services;

namespace MYG.Screenshots;

/// <summary>
/// MyG MobileMonitor ekran görüntüleri. Kullanım: MyG.MobileMonitor.Screenshots.exe &lt;çıktı klasörü&gt;
/// Controller (motor, port, sürücü) HİÇ çalıştırılmaz: kurucusu atlanır, alanlar reflection ile demo değerle doldurulur.
/// Gerçek PC adı/IP ekrana düşmesin diye ilgili metinler sonradan uydurma değerle değiştirilir.
/// </summary>
internal static class Program
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main(string[] args)
    {
        var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine("docs", "screenshots"));
        try
        {
            Shot.Watchdog(90);
            // UpdateManager kurucusu locator ister (App kurucusu UpdateService'i oluşturur); argümansız Run() hiçbir şey yapmaz
            Velopack.VelopackApp.Build().Run();
            Shot.UseResourcesOf(typeof(App).Assembly);
            // Kaynaklar (App.xaml) yüklenir; OnStartup (tepsi, motor, güncelleme denetimi) ÇALIŞMAZ.
            // App kurucusu Controller/UpdateService nesnelerini oluşturur ama başlatmaz (yalnızca ayar dosyasını okur; motor/ağ yok)
            var app = new App();
            app.InitializeComponent();
            Shot.SkipAppStartup();

            var controller = CreateDemoController();
            var main = new MainWindow(controller, new UpdateService());   // UpdateService kurucusu ağa çıkmaz

            Find<TextBlock>(main, "PcNameText").Text = "ATOLYE-PC-01";
            Find<TextBlock>(main, "PcIpText").Text = "IP: 192.168.1.20";
            Find<CheckBox>(main, "AutoStartBox").IsChecked = true;
            Find<CheckBox>(main, "ShareOnLaunchBox").IsChecked = true;
            var list = Find<ItemsControl>(main, "DeviceList");
            Find<TextBlock>(main, "EmptyText").Visibility = Visibility.Collapsed;   // cihaz listesi kurucudan sonra doldurulmadığı için elle
            var host = Shot.Adopt(main, 480, 740);

            var details = new Queue<string>(["Wi-Fi · 1340x800 · yatay · HEVC · 60 fps · 18 ms", "USB · dikey · H.264 · 60 fps · 9 ms"]);
            foreach (var tb in Descendants<TextBlock>(list).Where(t => t.Text == "Ek monitör"))
                if (details.Count > 0) tb.Text = details.Dequeue();
            Console.WriteLine("adım: ana pencere");
            Shot.Save(host, Path.Combine(outDir, "01-ana-pencere.png"));

            // QR penceresi: Controller "kapalı" durumda → kurucu QR sunucusu açmaz; adres/QR sonradan elle konur
            SetField(controller, "<State>k__BackingField", EngineState.Stopped);
            var qr = new QrWindow(controller);
            // Pencere kendi 1 sn'lik zamanlayıcısını açar; "süre doldu" yazmasın diye durdurulur
            ((System.Windows.Threading.DispatcherTimer)typeof(QrWindow).GetField("_timer", Any)!.GetValue(qr)!).Stop();
            const string url = "http://192.168.1.20:47990/pair?code=DEMO";
            Find<TextBlock>(qr, "UrlText").Text = url;
            var image = Find<Image>(qr, "QrImage");
            image.Source = (ImageSource)typeof(QrWindow).GetMethod("MakeQr", Any)!.Invoke(null, [url])!;
            image.Opacity = 1;
            Find<TextBlock>(qr, "StatusText").Text = "Geçerlilik: 09:42";
            Find<TextBlock>(qr, "ApkNote").Visibility = Visibility.Collapsed;
            var content = (FrameworkElement)qr.Content;
            content.Measure(new Size(420, double.PositiveInfinity));
            var qrHost = Shot.Adopt(qr, 420, Math.Ceiling(content.DesiredSize.Height));
            Console.WriteLine("adım: QR penceresi");
            Shot.Save(qrHost, Path.Combine(outDir, "02-qr-eslestirme.png"));

            Environment.Exit(0);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Environment.Exit(1);
            return 1;
        }
    }

    private static Controller CreateDemoController()
    {
        var c = (Controller)RuntimeHelpers.GetUninitializedObject(typeof(Controller));
        var devices = new ObservableCollection<PairedDevice>
        {
            new("11111111-aaaa-4bbb-8ccc-000000000001", "Galaxy Tab A7", EngineApi.MonitorPerm, true),
            new("11111111-aaaa-4bbb-8ccc-000000000002", "Redmi Note 9", EngineApi.MonitorPerm, true),
        };
        var engine = (EngineHost)RuntimeHelpers.GetUninitializedObject(typeof(EngineHost));
        SetField(engine, "<EngineExe>k__BackingField", @"C:\Program Files\MyG MobileMonitor\engine\sunshine.exe");
        SetField(c, "<Engine>k__BackingField", engine);
        SetField(c, "<Settings>k__BackingField", new AppSettings());   // Load() çağrılmaz: gerçek ayar dosyası okunmaz
        SetField(c, "<Devices>k__BackingField", devices);
        SetField(c, "<State>k__BackingField", EngineState.Running);
        SetField(c, "<StatusText>k__BackingField", "Paylaşım açık");
        return c;
    }

    private static void SetField(object target, string name, object? value) =>
        (target.GetType().GetField(name, Any) ?? throw new MissingFieldException(name)).SetValue(target, value);

    private static T Find<T>(FrameworkElement root, string name) where T : class =>
        root.FindName(name) as T ?? throw new InvalidOperationException(name + " bulunamadı");

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }
}
