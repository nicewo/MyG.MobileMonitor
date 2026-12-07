using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor;

public partial class MainWindow : Window
{
    readonly Controller _c;

    public MainWindow(Controller controller)
    {
        _c = controller;
        InitializeComponent();
        DeviceList.ItemsSource = _c.Devices;
        _c.Devices.CollectionChanged += (_, _) => EmptyText.Visibility = _c.Devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _c.StateChanged += () => Dispatcher.Invoke(Render);

        PcNameText.Text = _c.MachineName;
        AutoStartBox.IsChecked = AutoStart.IsEnabled();
        ShareOnLaunchBox.IsChecked = _c.Settings.StartSharingOnLaunch;
        Render();
    }

    Brush Res(string key) => (Brush)FindResource(key);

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

        var ip = _c.LocalIp;
        PcIpText.Text = ip is null ? "Ağ bağlantısı yok" : $"IP: {ip}";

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
                _ => "",
            };
        }
    }

    async void ToggleButton_Click(object sender, RoutedEventArgs e) => await _c.ToggleAsync();

    async void WarningButton_Click(object sender, RoutedEventArgs e)
    {
        WarningButton.IsEnabled = false;
        try { await _c.RunWarningActionAsync(); }
        finally { WarningButton.IsEnabled = true; }
    }

    void PinBox_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    async void PairButton_Click(object sender, RoutedEventArgs e)
    {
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
        if ((sender as Button)?.Tag is PairedDevice d)
            try { await _c.DisconnectAsync(d); } catch { }
    }

    async void Unpair_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not PairedDevice d) return;
        var r = MessageBox.Show(this, $"'{d.Name}' kaldırılsın mı? Tekrar bağlanmak için yeniden eşleştirmek gerekir.",
            "Cihazı kaldır", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r == MessageBoxResult.Yes)
            try { await _c.UnpairAsync(d); } catch { }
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

    void LogLink_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(EngineHost.LogFile))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{EngineHost.LogFile}\"") { UseShellExecute = true });
    }
}
