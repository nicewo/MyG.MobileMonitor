using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MyG.MobileMonitor;

/// <summary>Eşleşen cihaza yeni ad vermek için küçük pencere.</summary>
public sealed class RenameDialog : Window
{
    readonly TextBox _box;
    public string Value => _box.Text.Trim();

    public RenameDialog(Window owner, string current)
    {
        Owner = owner;
        Title = "Cihazı adlandır";
        Width = 360;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (TryFindResource("Bg") is Brush bg) Background = bg;
        if (TryFindResource("Text") is Brush fg) Foreground = fg;

        _box = new TextBox { Text = current, MaxLength = 40, Margin = new Thickness(0, 6, 0, 14) };
        if (TryFindResource("Input") is Style input) _box.Style = input;

        var ok = new Button { Content = "Kaydet", IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Vazgeç", IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        if (TryFindResource("Btn") is Style btn) ok.Style = btn;
        if (TryFindResource("GhostBtn") is Style ghost) cancel.Style = ghost;
        ok.Click += (_, _) => { if (Value.Length > 0) DialogResult = true; };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "Yeni ad (ör. Tecno telefon, Mutfak tableti):", Foreground = Foreground });
        panel.Children.Add(_box);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); Keyboard.Focus(_box); };
    }
}
