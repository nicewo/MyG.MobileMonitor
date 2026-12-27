using System.Drawing;
using System.Reflection;
using System.Windows;
using MyG.MobileMonitor.Services;
using Forms = System.Windows.Forms;

namespace MyG.MobileMonitor;

/// <summary>
/// Davranış:
/// - Pencere açıkken görev çubuğunda normal bir uygulama gibi durur.
/// - Kapat (X) → sistem tepsisine küçülür, paylaşım devam eder.
/// - Tepsi menüsünden "Çıkış" → motor ve ilgili her şey kapatılır, program tamamen kapanır.
/// - Windows oturumu kapanırken de motor kapatılır.
/// </summary>
public partial class App : System.Windows.Application
{
    EventWaitHandle? _showEvent;
    Forms.NotifyIcon? _tray;
    Forms.ToolStripMenuItem? _toggleItem;
    Icon? _iconIdle, _iconOn, _iconPaused;
    bool _trayHintShown;

    public Controller Controller { get; } = new();
    public UpdateService Updates { get; } = new();
    MainWindow? _window;
    bool _exiting;

    readonly ChargeMonitor _charge = new();
    ChargeOverlayWindow? _chargeWindow;
    Forms.ToolStripMenuItem? _chargeItem;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CrashLog.Install(this, AppSettings.DataDir);

        // İkinci açılış bu olayı tetikler → mevcut pencere öne gelir
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
        new Thread(() => { while (_showEvent.WaitOne()) Dispatcher.Invoke(ShowMainWindow); }) { IsBackground = true }.Start();

        SetupTray();
        Controller.StateChanged += () => Dispatcher.Invoke(UpdateTray);

        _window = new MainWindow(Controller, Updates);
        _window.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;          // X = tepsiye küçült
            _window.Hide();
            if (!_trayHintShown && _tray is not null)
            {
                _trayHintShown = true;
                _tray.ShowBalloonTip(3000, "MyG MobileMonitor", "Paylaşım arka planda devam ediyor. Kapatmak için tepsi simgesinden Çıkış'ı seçin.", Forms.ToolTipIcon.Info);
            }
        };

        if (!e.Args.Contains("--tray")) ShowMainWindow();

        _charge.Updated += list => Dispatcher.BeginInvoke(() => OnChargeReadings(list));
        Controller.Deck.ChargeReported += _charge.Report;
        Controller.Deck.ChargeLost += _charge.ReportLost;
        Controller.Deck.ChargeBackgroundChanged += _charge.SetBackground;
        if (Controller.Settings.ShowChargeOverlay)
        {
            _charge.Start();
            _ = Controller.Deck.SetChargeReportsAsync(true);
        }

        _ = Controller.InitializeAsync(resumeSharing: e.Args.Contains("--share"));
        _ = UpdateQuietlyAsync();
        _ = CheckUpdatesAsync();
    }

    /// <summary>
    /// İndirilen sürümü, pencere kapalıyken, PC'ye 5 dakikadır dokunulmamışken ve bağlı kimse yokken kurup tepside yeniden açar.
    /// </summary>
    async Task UpdateQuietlyAsync()
    {
        while (!_exiting)
        {
            await Task.Delay(TimeSpan.FromMinutes(1));
            if (_exiting || Updates.PendingVersion is null || _window?.IsVisible != false) continue;
            if (IdleTime() < TimeSpan.FromMinutes(5) || Controller.State == EngineState.Starting || !Controller.CanUpdateQuietly(DateTime.Now)) continue;
            _restartArgs = Controller.State == EngineState.Running ? ["--tray", "--share"] : ["--tray"];
            await ExitAsync(applyUpdateAndRestart: true);
            return;
        }
    }

    string[] _restartArgs = [];

    static TimeSpan IdleTime()
    {
        var i = new LastInput { Size = 8 };
        return GetLastInputInfo(ref i) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.Tick)) : TimeSpan.Zero;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct LastInput { public uint Size, Tick; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);

    async Task CheckUpdatesAsync()
    {
        // Program günlerce tepside açık kalabilir: yalnız açılışta değil, düzenli denetlenir
        await Task.Delay(TimeSpan.FromSeconds(5));
        string? announced = null;
        while (!_exiting)
        {
            var (ready, message) = await Task.Run(() => Updates.CheckAndDownloadAsync());
            if (_exiting) return;
            Dispatcher.Invoke(() =>
            {
                _window?.ShowUpdateStatus(ready, message);
                if (!ready || Updates.PendingVersion == announced) return;
                announced = Updates.PendingVersion;
                _tray?.ShowBalloonTip(8000, "MyG MobileMonitor güncellemesi hazır", $"v{announced} indirildi. PC boştayken kendiliğinden kurulur; hemen kurmak için tıklayıp Yeniden başlat'a basın.", Forms.ToolTipIcon.Info);
            });
            await Task.Delay(TimeSpan.FromMinutes(30));
        }
    }

    public void ShowMainWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;  // öne getirmeyi garantile
        _window.Topmost = false;
    }

    void OnChargeReadings(IReadOnlyList<ChargeReading> list)
    {
        if (list.Count == 0 || !Controller.Settings.ShowChargeOverlay) { _chargeWindow?.Hide(); return; }
        _chargeWindow ??= new ChargeOverlayWindow();
        _chargeWindow.SetReadings(list);
    }

    /// <summary>Masaüstündeki şarj göstergesini aç/kapat (ayar kalıcı).</summary>
    public void SetChargeOverlay(bool on)
    {
        Controller.Settings.ShowChargeOverlay = on;
        Controller.Settings.Save();
        if (on) _charge.Start(); else _charge.Stop();
        _ = Task.Run(() => Controller.Deck.SetChargeReportsAsync(on));   // sunucuyu açıp kapatabilir; arayüzü bekletmesin
        if (_chargeItem is not null) _chargeItem.Checked = on;
        _window?.SyncChargeOverlay(on);
    }

    static Icon LoadIcon(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
        return new Icon(s, Forms.SystemInformation.SmallIconSize);
    }

    void SetupTray()
    {
        _iconIdle = LoadIcon("tray-idle.ico");
        _iconOn = LoadIcon("tray-playing.ico");
        _iconPaused = LoadIcon("tray-pausing.ico");

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Aç", null, (_, _) => ShowMainWindow());
        _toggleItem = new Forms.ToolStripMenuItem("Paylaşımı başlat", null, async (_, _) => await Controller.ToggleAsync());
        menu.Items.Add(_toggleItem);
        _chargeItem = new Forms.ToolStripMenuItem("Şarj göstergesi (saat üstü)", null, (_, _) => SetChargeOverlay(!Controller.Settings.ShowChargeOverlay))
        {
            Checked = Controller.Settings.ShowChargeOverlay,
        };
        menu.Items.Add(_chargeItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Çıkış (paylaşımı kapatır)", null, async (_, _) => await ExitAsync());

        _tray = new Forms.NotifyIcon
        {
            Icon = _iconIdle,
            Text = "MyG MobileMonitor",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.BalloonTipClicked += (_, _) => ShowMainWindow();
        _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowMainWindow(); };
        UpdateTray();
    }

    void UpdateTray()
    {
        if (_tray is null) return;
        var s = Controller.State;
        _tray.Icon = s switch
        {
            EngineState.Running => _iconOn,
            EngineState.Starting or EngineState.Stopping => _iconPaused,
            _ => _iconIdle,
        };
        var text = s switch
        {
            EngineState.Running => "MyG MobileMonitor - paylaşım açık",
            EngineState.Starting => "MyG MobileMonitor - başlatılıyor",
            _ => "MyG MobileMonitor - paylaşım kapalı",
        };
        _tray.Text = text.Length > 63 ? text[..63] : text;
        if (_toggleItem is not null)
            _toggleItem.Text = s == EngineState.Running ? "Paylaşımı durdur" : "Paylaşımı başlat";
    }

    /// <summary>Tam çıkış: motor kapatılır, varsa indirilen güncelleme kapanışta kurulur.</summary>
    public async Task ExitAsync(bool applyUpdateAndRestart = false)
    {
        if (_exiting) return;
        _exiting = true;
        _window?.ShowClosingOverlay();
        await Controller.StopAsync();
        await Controller.Deck.DisposeAsync();
        _charge.Stop();
        _chargeWindow?.Close();
        Cleanup.StopAdb();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }

        if (applyUpdateAndRestart) Updates.ApplyAndRestart(_restartArgs);   // süreç burada sonlanır
        else Updates.ApplyOnExit();

        _window?.Close();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Oturum kapanıyor / Windows kapanıyor: beklemeden PC sesini aç, motoru kapat
        Controller.RestoreAudio();
        Controller.Engine.KillNow();
        _charge.Stop();
        Cleanup.StopAdb();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Controller.RestoreAudio();
        Controller.Engine.KillNow();
        _tray?.Dispose();
        base.OnExit(e);
    }
}
