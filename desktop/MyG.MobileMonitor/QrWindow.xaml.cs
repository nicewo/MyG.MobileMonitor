using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyG.MobileMonitor.Services;
using QRCoder;

namespace MyG.MobileMonitor;

/// <summary>QR ile telefon ekleme penceresi. Yeni cihaz eşleşince "Eşleşti" gösterip kapanır.</summary>
public partial class QrWindow : Window
{
    readonly Controller _c;
    readonly HashSet<string> _known;
    readonly DispatcherTimer _timer;
    DateTime _expires;

    public QrWindow(Controller c)
    {
        _c = c;
        InitializeComponent();
        _known = c.Devices.Select(d => d.Uuid).ToHashSet();
        ApkNote.Visibility = QrPairingServer.HasApk ? Visibility.Collapsed : Visibility.Visible;

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher);
        c.Devices.CollectionChanged += OnDevicesChanged;
        Closed += (_, _) =>
        {
            _timer.Stop();
            c.Devices.CollectionChanged -= OnDevicesChanged;
            c.CloseQrSession();
        };
        NewQr();
    }

    void NewQr()
    {
        var url = _c.OpenQrSession();
        if (url is null)
        {
            StatusText.Text = "Paylaşım kapalı ya da ağ bağlantısı yok.";
            QrImage.Source = null;
            UrlText.Text = "";
            return;
        }
        UrlText.Text = url;
        QrImage.Source = MakeQr(url);
        _expires = DateTime.Now.AddMinutes(10);
        _timer.Start();
        Tick();
    }

    static BitmapImage MakeQr(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(12);
        var img = new BitmapImage();
        using var ms = new MemoryStream(png);
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }

    void Tick()
    {
        var left = _expires - DateTime.Now;
        if (left <= TimeSpan.Zero)
        {
            _timer.Stop();
            StatusText.Text = "QR'ın süresi doldu — Yeni QR'a basın.";
            QrImage.Opacity = 0.2;
            _c.CloseQrSession();
            return;
        }
        QrImage.Opacity = 1;
        StatusText.Text = $"Geçerlilik: {left:mm\\:ss}";
    }

    void OnDevicesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        var added = _c.Devices.FirstOrDefault(d => !_known.Contains(d.Uuid));
        if (added is null) return;
        _timer.Stop();
        DoneText.Text = $"Eşleşti: {added.Name}";
        DoneOverlay.Visibility = Visibility.Visible;
        StatusText.Text = "Telefon ek monitör olarak bağlanabilir.";
        _c.CloseQrSession();
        var close = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        close.Tick += (_, _) => { close.Stop(); Close(); };
        close.Start();
    }

    void OnRefresh(object sender, RoutedEventArgs e)
    {
        DoneOverlay.Visibility = Visibility.Collapsed;
        NewQr();
    }

    void OnClose(object sender, RoutedEventArgs e) => Close();
}
