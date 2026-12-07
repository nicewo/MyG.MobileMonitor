using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows;
using MyG.MobileMonitor.Services;
using Forms = System.Windows.Forms;

namespace MyG.MobileMonitor;

public partial class App : System.Windows.Application
{
    const string MutexName = @"Global\MyG.MobileMonitor.SingleInstance";
    const string ShowEventName = @"Global\MyG.MobileMonitor.Show";

    Mutex? _mutex;
    EventWaitHandle? _showEvent;
    Forms.NotifyIcon? _tray;
    Forms.ToolStripMenuItem? _toggleItem;
    Icon? _iconIdle, _iconOn, _iconPaused;

    public Controller Controller { get; } = new();
    MainWindow? _window;
    bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Tek örnek: ikinci açılış mevcut pencereyi öne getirir
        _mutex = new Mutex(true, MutexName, out bool isNew);
        if (!isNew)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() => { while (_showEvent.WaitOne()) Dispatcher.Invoke(ShowMainWindow); }) { IsBackground = true }.Start();

        SetupTray();
        Controller.StateChanged += () => Dispatcher.Invoke(UpdateTray);

        _window = new MainWindow(Controller);
        _window.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;          // kapatma = tepsiye küçült
            _window.Hide();
        };

        bool startHidden = e.Args.Contains("--tray");
        if (!startHidden) ShowMainWindow();

        _ = Controller.InitializeAsync();
    }

    void ShowMainWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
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
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Çıkış", null, async (_, _) => await ExitAsync());

        _tray = new Forms.NotifyIcon
        {
            Icon = _iconIdle,
            Text = "MyG MobileMonitor",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowMainWindow();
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

    public async Task ExitAsync()
    {
        _exiting = true;
        await Controller.StopAsync();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Controller.Engine.KillNow();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
