using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor;

public partial class MainWindow : Window
{
    const int DwmwaUseImmersiveDarkMode = 20;
    const int DwmwaWindowCornerPreference = 33;
    const int DwmwcpRound = 2;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    readonly Controller _c;
    readonly UpdateService _updates;

    public MainWindow(Controller controller, UpdateService updates)
    {
        _c = controller;
        _updates = updates;
        InitializeComponent();

        DeviceList.ItemsSource = _c.Devices;
        _c.Devices.CollectionChanged += (_, _) => EmptyText.Visibility = _c.Devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DiscoveredList.ItemsSource = _c.Discovered;
        _c.Discovered.CollectionChanged += (_, _) => UpdateDiscoveredHint();
        _c.StateChanged += () => Dispatcher.Invoke(Render);

        VersionRun.Text = $"v{_updates.CurrentVersion}";
        PcNameText.Text = _c.MachineName;
        AutoStartBox.IsChecked = AutoStart.IsEnabled();
        ShareOnLaunchBox.IsChecked = _c.Settings.StartSharingOnLaunch;
        ChargeOverlayBox.IsChecked = _c.Settings.ShowChargeOverlay;
        ModeUsb.IsChecked = _c.Settings.IsUsbMode;
        ModeWifi.IsChecked = !_c.Settings.IsUsbMode;
        UsbDebugBox.IsChecked = _c.Settings.UsbDebugSetup;
        UsbAccessoryBox.IsChecked = _c.Settings.UsbAccessory && UsbDkInstaller.IsInstalled();

        SourceInitialized += (_, _) => ApplyDwmStyle();
        StateChanged += (_, _) =>
        {
            // Ekranı kaplayınca Windows pencereyi kenar kalınlığı kadar dışarı taşırır; içerik kesilmesin
            var max = WindowState == WindowState.Maximized;
            var f = SystemParameters.WindowResizeBorderThickness;
            RootBorder.Margin = max ? new Thickness(f.Left + 4, f.Top + 4, f.Right + 4, f.Bottom + 4) : new Thickness(0);
            RootBorder.BorderThickness = new Thickness(max ? 0 : 1);
        };
        PinBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) PairButton_Click(PairButton, new RoutedEventArgs()); };
        Render();
    }

    /// <summary>Windows 11: yuvarlak köşe + koyu çerçeve. Windows 10'da sessizce yok sayılır.</summary>
    void ApplyDwmStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int round = DwmwcpRound, dark = 1;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    Brush Res(string key) => (Brush)FindResource(key);
    static App CurrentApp => (App)System.Windows.Application.Current;

    void Render()
    {
        var s = _c.State;
        StatusText.Text = _c.StatusText;
        StatusDot.Fill = s switch
        {
            EngineState.Running => Res("Green"),
            EngineState.Starting or EngineState.Stopping => Res("Orange"),
            EngineState.Error => Res("Red"),
            _ => Res("SubText"),
        };

        ToggleButton.Content = s == EngineState.Running ? "Paylaşımı Durdur" : "Paylaşımı Başlat";
        ToggleButton.Background = s == EngineState.Running ? Res("Red") : Res("Blue");
        ToggleButton.IsEnabled = s is not (EngineState.Starting or EngineState.Stopping) && _c.Engine.EngineExe is not null;
        PairButton.IsEnabled = s == EngineState.Running;
        QrButton.IsEnabled = s == EngineState.Running;

        var ip = _c.LocalIp;
        PcIpText.Text = ip is null ? "Ağ bağlantısı yok" : $"IP: {ip}";

        ModeWifi.IsEnabled = ModeUsb.IsEnabled = s is not (EngineState.Starting or EngineState.Stopping);
        var usbText = _c.Settings.IsUsbMode ? _c.UsbStatus : "";
        if (_c.Settings.IsUsbMode && s != EngineState.Running) usbText = "USB modu: paylaşım başlayınca tablet kabloyla takılı olmalı.";
        UsbStatusText.Text = usbText;
        UsbStatusText.Visibility = string.IsNullOrEmpty(usbText) ? Visibility.Collapsed : Visibility.Visible;
        RefreshButton.IsEnabled = s == EngineState.Running;
        UsbDebugBox.Visibility = UsbAccessoryBox.Visibility = _c.Settings.IsUsbMode ? Visibility.Visible : Visibility.Collapsed;
        UpdateAoaProbeVisibility();
        UpdateDiscoveredHint();

        if (_c.Warning is null)
        {
            WarningBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            WarningBox.Visibility = Visibility.Visible;
            WarningText.Text = _c.Warning;
            WarningButton.Visibility = _c.WarningActionKind == WarningAction.None ? Visibility.Collapsed : Visibility.Visible;
            WarningButton.Content = _c.WarningActionKind switch
            {
                WarningAction.StopApollo => "Apollo'yu durdur",
                WarningAction.InstallDriver => "Sürücüyü kur",
                WarningAction.OpenLog => "Kayıtları aç",
                WarningAction.OpenDriverLog => "Ayrıntıyı aç",
                _ => "",
            };
        }
    }

    void UpdateDiscoveredHint()
    {
        DiscoveredHint.Text = _c.Discovered.Count > 0 ? ""
            : _c.State != EngineState.Running ? "Paylaşım kapalı."
            : _c.Settings.IsUsbMode && !_c.Settings.UsbDebugSetup ? "USB hata ayıklama ile kurulum kapalı; USB cihazları listelenmez."
            : _c.Settings.IsUsbMode ? "USB'de yeni cihaz yok."
            : "Wi-Fi modu: yeni cihazları QR veya PIN ile ekle. USB keşfi için bağlantı türünü USB kablo yap.";
    }

    // ---- Güncelleme ----

    public void ShowUpdateStatus(bool ready, string message)
    {
        UpdateLink.Content = message;
        if (ready)
        {
            UpdateText.Text = $"Yeni sürüm indirildi ({message}). Yeniden başlatınca kurulur; ya da program kapanırken kendiliğinden kurulur.";
            UpdateBox.Visibility = Visibility.Visible;
        }
    }

    async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        UpdateLink.IsEnabled = false;
        UpdateLink.Content = "Denetleniyor…";
        try
        {
            var (ready, message) = await Task.Run(() => _updates.CheckAndDownloadAsync());
            ShowUpdateStatus(ready, message);
        }
        finally { UpdateLink.IsEnabled = true; }
    }

    async void OnRestartForUpdate(object sender, RoutedEventArgs e) => await CurrentApp.ExitAsync(applyUpdateAndRestart: true);

    // ---- Başlık çubuğu ----

    void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    void OnCloseClick(object sender, RoutedEventArgs e) => Close();   // App: tepsiye küçültür
    async void OnExitClick(object sender, RoutedEventArgs e) => await CurrentApp.ExitAsync();

    public void ShowClosingOverlay()
    {
        ClosingOverlay.Visibility = Visibility.Visible;
        IsEnabled = false;
    }

    // ---- Paylaşım ----

    async void ToggleButton_Click(object sender, RoutedEventArgs e) => await _c.ToggleAsync();

    async void WarningButton_Click(object sender, RoutedEventArgs e)
    {
        WarningButton.IsEnabled = false;
        try { await _c.RunWarningActionAsync(); }
        finally { WarningButton.IsEnabled = true; }
    }

    void PinBox_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    async void Mode_Click(object sender, RoutedEventArgs e)
    {
        ModeWifi.IsEnabled = ModeUsb.IsEnabled = false;
        try { await _c.SetConnectionModeAsync(ModeUsb.IsChecked == true); }
        finally { Render(); }
    }

    void QrButton_Click(object sender, RoutedEventArgs e)
    {
        var w = new QrWindow(_c) { Owner = this };
        w.ShowDialog();
    }

    async void PairButton_Click(object sender, RoutedEventArgs e)
    {
        if (!PairButton.IsEnabled) return;
        var pin = PinBox.Text.Trim();
        if (pin.Length != 4) { ShowPairResult("PIN 4 haneli olmalı.", ok: false); return; }

        PairButton.IsEnabled = false;
        try
        {
            bool ok = await _c.PairAsync(pin, NameBox.Text);
            ShowPairResult(ok ? "Eşleşti. Tablette bu PC'ye dokununca ek ekran olarak bağlanır."
                              : "PIN kabul edilmedi. Tablette PIN ekranının açık olduğundan emin olup tekrar deneyin.", ok);
            if (ok) PinBox.Clear();
        }
        catch (Exception ex) { ShowPairResult("Eşleştirme hatası: " + ex.Message, ok: false); }
        finally { PairButton.IsEnabled = _c.State == EngineState.Running; }
    }

    void ShowPairResult(string text, bool ok)
    {
        PairResult.Text = text;
        PairResult.Foreground = ok ? Res("Green") : Res("Red");
        PairResult.Visibility = Visibility.Visible;
    }

    async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is DeviceEntry d)
            try { await _c.DisconnectAsync(d.Device); } catch { }
    }

    async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not DeviceEntry d) return;
        var dlg = new RenameDialog(this, d.Name);
        if (dlg.ShowDialog() != true || dlg.Value == d.Name) return;
        try { await _c.RenameAsync(d.Device, dlg.Value); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Ad değiştirilemedi", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    async void Unpair_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not DeviceEntry d) return;
        var r = MessageBox.Show(this, $"'{d.Name}' kaldırılsın mı? Eşleşme ve cihaz profili silinir; tekrar bağlanmak için yeniden eşleştirmek gerekir.",
            "Cihazı kaldır", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r == MessageBoxResult.Yes)
            try { await _c.UnpairAsync(d.Device); } catch { }
    }

    async void SetupMonitor_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not DeviceEntry d) return;
        var r = MessageBox.Show(this,
            $"'{d.Name}' ek monitör olarak kurulsun mu?\n\nBu cihaza dokunma, kalem, fare, klavye ve pano izni verilir; her bağlantıda sanal ekran açılır.",
            "Monitör olarak kur", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        try { await _c.SetupAsMonitorAsync(d.Device); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Kurulamadı", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    async void ModeMonitor_Click(object sender, RoutedEventArgs e) => await ChangeModeAsync(sender, DeviceMode.Monitor);
    async void ModeDeck_Click(object sender, RoutedEventArgs e) => await ChangeModeAsync(sender, DeviceMode.Deck);

    async Task ChangeModeAsync(object sender, DeviceMode mode)
    {
        if ((sender as Button)?.Tag is not DeviceEntry d || d.Mode == mode) return;
        var (title, text) = mode == DeviceMode.Monitor
            ? ("Monitör olarak kullan", $"'{d.Name}' ek monitör olarak kullanılsın mı?\n\nBu cihaza dokunma, kalem, fare, klavye ve pano izni verilir; her bağlantıda sanal ekran açılır.")
            : ("Deck olarak kullan", $"'{d.Name}' Deck (kontrol paneli) olarak kullanılsın mı?\n\nPaneldeki düğmeler bu PC'de tuş gönderebilir, sesi ayarlayabilir, uygulama açabilir (izni cihaz ayarlarından kapatabilirsiniz). Açık yayın oturumu kapatılır ve monitör izinleri kaldırılır; eşleşme korunur, istediğinizde Monitör'e dönebilirsiniz.");
        // İki modu da bir kez onaylamış cihazda yeniden sorulmaz; tablet kendiliğinden yeni moda geçer
        if (d.Profile?.CanControlPc is null && MessageBox.Show(this, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { await _c.ChangeDeviceModeAsync(d, mode); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Mod değiştirilemedi", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    void Discovered_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not DiscoveredDevice d) return;
        if (d.CanPair)
        {
            var r = MessageBox.Show(this,
                $"USB ile bağlanan '{d.Model}' eşleştirilsin mi?\n\nGerekirse uygulama kurulur/güncellenir, USB ağı açılır, cihaz bu PC ile eşleştirilir ve ek monitör olarak kurulur.",
                "USB cihazını eşleştir", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
        }
        _c.ConnectDiscovered(d);
    }

    void EditDeck_Click(object sender, RoutedEventArgs e) => new DeckEditorWindow(this, _c.Deck.Profiles, _c.Deck.Shortcuts).ShowDialog();

    async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        try { await _c.RefreshNowAsync(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Yenilenemedi", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { RefreshButton.IsEnabled = _c.State == EngineState.Running; }
    }

    async void Settings_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not DeviceEntry d) return;
        var dlg = new DeviceDetailWindow(this, d, _c.Deck.Profiles.GetAll());
        if (dlg.ShowDialog() != true) return;
        var s = dlg.Result;
        if (s.Mode == DeviceMode.Monitor && !d.Device.IsMonitorConfigured)
        {
            var r = MessageBox.Show(this,
                $"'{d.Name}' ek monitör olarak kurulsun mu?\n\nBu cihaza dokunma, kalem, fare, klavye ve pano izni verilir; her bağlantıda sanal ekran açılır.",
                "Monitör olarak kur", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
        }
        try { await _c.ApplyDeviceSettingsAsync(d, s, dlg.UnlinkUsb); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Ayarlar kaydedilemedi", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    void UsbDebugBox_Click(object sender, RoutedEventArgs e)
    {
        bool on = UsbDebugBox.IsChecked == true;
        if (on)
        {
            var r = MessageBox.Show(this,
                "USB hata ayıklama ile otomatik kurulum açılsın mı?\n\n" +
                "Telefonda Geliştirici seçenekleri → USB hata ayıklama açık olmalı ve bu PC'ye izin verilmeli. " +
                "Bu izin bilgisayara telefonda geniş yetki verir (uygulama kurma, ayarları açma, ekrana dokunma). " +
                "Yalnızca güvendiğiniz bilgisayarda açın; kurulumdan sonra telefonda kapatabilirsiniz.\n\n" +
                "Kapalıyken telefonda USB tethering'i kendiniz açıp uygulamadan bu PC'yi seçersiniz.",
                "USB hata ayıklama", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) { UsbDebugBox.IsChecked = false; return; }
        }
        _c.SetUsbDebugSetup(on);
    }

    async void UsbAccessoryBox_Click(object sender, RoutedEventArgs e)
    {
        bool on = UsbAccessoryBox.IsChecked == true;
        if (on && !UsbDkInstaller.IsInstalled())
        {
            var r = MessageBox.Show(this,
                "USB aksesuar bağlantısı için UsbDk sürücüsü gerekiyor.\n\n" +
                $"UsbDk {UsbDkInstaller.Version} (Daynix, açık kaynak, ~{UsbDkInstaller.SizeBytes / 1_000_000} MB) GitHub'dan indirilip doğrulanacak ve kurulacak. " +
                "Windows yönetici izni isteyecek. Sürücü telefonu yalnız bağlantı sırasında ele geçirir; diğer USB cihazları etkilenmez.\n\n" +
                "Şimdi kurulsun mu?",
                "Sürücü gerekli", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) { UsbAccessoryBox.IsChecked = false; return; }

            UsbAccessoryBox.IsEnabled = false;
            var old = UsbAccessoryBox.Content;
            var (result, error) = await UsbDkInstaller.InstallAsync(new Progress<string>(m => UsbAccessoryBox.Content = m));
            UsbAccessoryBox.Content = old;
            UsbAccessoryBox.IsEnabled = true;
            switch (result)
            {
                case DriverInstallResult.Cancelled:
                    UsbAccessoryBox.IsChecked = false; return;
                case DriverInstallResult.Failed:
                    UsbAccessoryBox.IsChecked = false;
                    MessageBox.Show(this, error ?? "Bilinmeyen hata", "UsbDk kurulamadı", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                case DriverInstallResult.InstalledRebootRequired:
                    MessageBox.Show(this, "UsbDk kuruldu. Etkin olması için bilgisayarı yeniden başlatın.", "Yeniden başlatma gerekli", MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
            }
        }
        _c.Settings.UsbAccessory = on;
        _c.Settings.Save();
        UpdateAoaProbeVisibility();
    }

    void UpdateAoaProbeVisibility() =>
        AoaProbeButton.Visibility = _c.Settings.IsUsbMode && UsbAccessoryBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    async void AoaProbe_Click(object sender, RoutedEventArgs e)
    {
        AoaProbeButton.IsEnabled = false;
        var old = AoaProbeButton.Content;
        AoaProbeButton.Content = "Deneniyor…";
        string report;
        try
        {
            var ver = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.0.0";
            report = await Task.Run(() => MyG.MobileMonitor.Services.Aoa.AoaProbe.RunAsync(ver));
        }
        catch (Exception ex) { report = ex.Message; }
        finally { AoaProbeButton.Content = old; AoaProbeButton.IsEnabled = true; }
        MessageBox.Show(this, report, "USB aksesuar denemesi", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void AutoStartBox_Click(object sender, RoutedEventArgs e)
    {
        AutoStart.Set(AutoStartBox.IsChecked == true);
        AutoStartBox.IsChecked = AutoStart.IsEnabled();
    }

    void ShareOnLaunchBox_Click(object sender, RoutedEventArgs e)
    {
        _c.Settings.StartSharingOnLaunch = ShareOnLaunchBox.IsChecked == true;
        _c.Settings.Save();
    }

    void ChargeOverlayBox_Click(object sender, RoutedEventArgs e) =>
        ((App)System.Windows.Application.Current).SetChargeOverlay(ChargeOverlayBox.IsChecked == true);

    public void SyncChargeOverlay(bool on) => ChargeOverlayBox.IsChecked = on;

    void LogLink_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(EngineHost.LogFile))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{EngineHost.LogFile}\"") { UseShellExecute = true });
    }
}
