using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MyG.MobileMonitor.Deck;
using MyG.MobileMonitor.Devices;

namespace MyG.MobileMonitor;

/// <summary>Eşleşmiş cihazın detay paneli: kullanım modu, otomatik başlatma, yeniden bağlanma, tercih edilen bağlantı, USB bağı.</summary>
public sealed class DeviceDetailWindow : Window
{
    readonly RadioButton _monitor, _deck, _none, _tAuto, _tUsb, _tWifi;
    readonly CheckBox _autoStart, _autoReconnect, _unlinkUsb, _canEditDeck, _canControlPc;
    readonly ComboBox _deckProfile;

    public DeviceSettings Result { get; private set; }
    public bool UnlinkUsb => _unlinkUsb.IsChecked == true;

    public DeviceDetailWindow(Window owner, DeviceEntry e, IReadOnlyList<DeckProfile> deckProfiles)
    {
        Owner = owner;
        Title = "Cihaz ayarları";
        Width = 430;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (TryFindResource("Bg") is Brush bg) Background = bg;
        if (TryFindResource("Text") is Brush fg) Foreground = fg;
        var sub = TryFindResource("SubText") as Brush ?? Brushes.Gray;

        var s = Result = DeviceInventory.SettingsOf(e);
        var panel = new StackPanel { Margin = new Thickness(18) };

        panel.Children.Add(new TextBlock { Text = e.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Foreground });
        panel.Children.Add(new TextBlock { Text = e.StatusText, Foreground = sub, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = $"Kimlik: {(e.Uuid.Length > 12 ? e.Uuid[..12] + "…" : e.Uuid)}",
            Foreground = sub, FontSize = 11, Margin = new Thickness(0, 2, 0, 0), ToolTip = e.Uuid,
        });

        panel.Children.Add(Section("KULLANIM MODU", sub));
        _monitor = Radio("Monitör — ek ekran, dokunma ve kalem", "mode", s.Mode == DeviceMode.Monitor);
        _deck = Radio("Deck — kontrol paneli; ekran yayını yok, monitör izinleri kapatılır", "mode", s.Mode == DeviceMode.Deck);
        _none = Radio("Kullanılmıyor — eşleşme kalır, bağlantı kesilir ve izinler kapatılır", "mode", s.Mode == DeviceMode.None);
        panel.Children.Add(_monitor);
        panel.Children.Add(_deck);
        panel.Children.Add(_none);
        if (s.Mode == DeviceMode.Monitor && !e.Device.IsMonitorConfigured)
            panel.Children.Add(Hint("Motorda monitör izinleri eksik. Kaydet'e basınca yeniden kurulur.", sub));

        panel.Children.Add(Section("DECK", sub));
        panel.Children.Add(new TextBlock { Text = "Deck profili", Foreground = sub, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        _deckProfile = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        var assigned = s.DeckProfileId ?? DeckProfileStore.DefaultProfileId;
        foreach (var dp in deckProfiles)
        {
            var item = new ComboBoxItem { Content = dp.Id == DeckProfileStore.DefaultProfileId ? $"{dp.Content.Name} (ortak)" : dp.Content.Name, Tag = dp.Id };
            _deckProfile.Items.Add(item);
            if (dp.Id == assigned) _deckProfile.SelectedItem = item;
        }
        if (_deckProfile.SelectedItem is null && _deckProfile.Items.Count > 0) _deckProfile.SelectedIndex = 0;   // silinmiş profil → varsayılan
        panel.Children.Add(_deckProfile);
        _canControlPc = Check("Bu cihaz PC'yi kontrol edebilir (düğmeler, ses, uygulama açma)", s.CanControlPc == true);
        _canControlPc.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(_canControlPc);
        _canEditDeck = Check("Bu cihaz Deck yerleşimini düzenleyebilir", s.CanEditDeck);
        panel.Children.Add(_canEditDeck);
        panel.Children.Add(Hint("İzinler yalnız buradan verilir. Düğmeler PC'deki hazır listeden ya da senin eklediğin kısayollardan çalışır.", sub));

        panel.Children.Add(Section("BAĞLANTI", sub));
        _autoStart = Check("USB'de takılınca otomatik başlat", s.AutoStartWhenDiscovered);
        _autoReconnect = Check("Bağlantı koparsa yeniden bağlan", s.AutoReconnect);
        panel.Children.Add(_autoStart);
        panel.Children.Add(_autoReconnect);
        panel.Children.Add(new TextBlock { Text = "Tercih edilen bağlantı", Foreground = sub, FontSize = 12, Margin = new Thickness(0, 10, 0, 4) });
        var tp = new StackPanel { Orientation = Orientation.Horizontal };
        _tAuto = Radio("Otomatik", "transport", s.PreferredTransport == DeviceTransport.Auto);
        _tUsb = Radio("USB", "transport", s.PreferredTransport == DeviceTransport.Usb);
        _tWifi = Radio("Wi-Fi", "transport", s.PreferredTransport == DeviceTransport.Wifi);
        foreach (var r in new[] { _tAuto, _tUsb, _tWifi }) { r.Margin = new Thickness(0, 0, 16, 0); tp.Children.Add(r); }
        panel.Children.Add(tp);
        panel.Children.Add(Hint("Wi-Fi seçiliyse USB'de takılınca otomatik başlatılmaz; Keşfedilen cihazlar'dan elle bağlanabilirsiniz.", sub));

        panel.Children.Add(Section("USB BAĞI", sub));
        var serial = e.Profile?.UsbSerial;
        panel.Children.Add(new TextBlock
        {
            Text = serial is null ? "Bağlı USB seri numarası yok. İlk USB eşleştirmesinde kurulur." : $"Seri numarası: {serial}",
            Foreground = serial is null ? sub : Foreground, TextWrapping = TextWrapping.Wrap,
        });
        _unlinkUsb = Check("USB bağını kaldır (bir sonraki takılışta onay istenir)", false);
        _unlinkUsb.Visibility = serial is null ? Visibility.Collapsed : Visibility.Visible;
        panel.Children.Add(_unlinkUsb);

        void Sync()
        {
            _autoStart.IsEnabled = _monitor.IsChecked == true;
            _canControlPc.IsEnabled = _deck.IsChecked == true;
            _canEditDeck.IsEnabled = _deck.IsChecked == true;
            _deckProfile.IsEnabled = _deck.IsChecked == true;
        }
        _monitor.Checked += (_, _) => Sync();
        _deck.Checked += (_, _) => Sync();
        _none.Checked += (_, _) => Sync();
        Sync();

        var ok = new Button { Content = "Kaydet", IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Vazgeç", IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        if (TryFindResource("Btn") is Style btn) ok.Style = btn;
        if (TryFindResource("GhostBtn") is Style ghost) cancel.Style = ghost;
        ok.Click += (_, _) =>
        {
            var mode = _monitor.IsChecked == true ? DeviceMode.Monitor : _deck.IsChecked == true ? DeviceMode.Deck : DeviceMode.None;
            var transport = _tUsb.IsChecked == true ? DeviceTransport.Usb : _tWifi.IsChecked == true ? DeviceTransport.Wifi : DeviceTransport.Auto;
            Result = new DeviceSettings(mode, _autoStart.IsChecked == true, _autoReconnect.IsChecked == true, transport,
                _canEditDeck.IsChecked == true,
                (_deckProfile.SelectedItem as ComboBoxItem)?.Tag is string id && id != DeckProfileStore.DefaultProfileId ? id : null,
                _deck.IsChecked == true || s.CanControlPc is not null ? _canControlPc.IsChecked == true : null);
            DialogResult = true;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        Content = panel;
    }

    static TextBlock Section(string text, Brush sub) =>
        new() { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = sub, Margin = new Thickness(0, 16, 0, 7) };

    static TextBlock Hint(string text, Brush sub) =>
        new() { Text = text, FontSize = 11, Foreground = sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };

    RadioButton Radio(string text, string group, bool on) =>
        new() { Content = text, GroupName = group, IsChecked = on, Foreground = Foreground, Margin = new Thickness(0, 0, 0, 5), VerticalContentAlignment = VerticalAlignment.Center };

    CheckBox Check(string text, bool on) =>
        new() { Content = text, IsChecked = on, Foreground = Foreground, Margin = new Thickness(0, 0, 0, 6) };
}
