using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MyG.MobileMonitor.Deck;
using Path = System.IO.Path;

namespace MyG.MobileMonitor;

/// <summary>
/// Deck paneli düzenleyici: solda sayfalar, ortada tablet görünümü (sürükleyerek sıralanır), sağda eklenebilir
/// widget, düğme ve kısayollar. Kaydedilen profil bağlı tabletlere anında gider.
/// </summary>
public sealed class DeckEditorWindow : Window
{
    const int Columns = 8;

    readonly DeckProfileStore _store;
    readonly DeckShortcutStore _shortcuts;
    readonly Deck.Commands.DeckOutputs? _outputs;
    readonly string _profileId;
    long _revision;
    string _name = "";
    readonly List<DeckPage> _pages = new();
    int _page;
    string? _selected;
    bool _dirty, _loading;
    Point _dragStart;

    readonly ListBox _pageList = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, MinHeight = 60 };
    readonly TextBox _pageApps = new() { ToolTip = "Uzantısız program adları, virgülle: chrome, msedge", TextWrapping = TextWrapping.Wrap };
    readonly TextBox _pageTitle = new() { MaxLength = DeckProfileValidator.MaxTitle };
    readonly Grid _preview = new();
    readonly StackPanel _gallery = new();
    readonly WrapPanel _props = new() { MinHeight = 40, Margin = new Thickness(0, 12, 0, 0) };
    readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    public DeckEditorWindow(Window owner, DeckProfileStore store, DeckShortcutStore shortcuts, string profileId = DeckProfileStore.DefaultProfileId, Deck.Commands.DeckOutputs? outputs = null)
    {
        _outputs = outputs;
        _store = store;
        _shortcuts = shortcuts;
        _profileId = profileId;
        Owner = owner;
        Title = "Deck paneli düzenle";
        Width = 1120;
        Height = 740;
        MinWidth = 900;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Res("Bg");
        Foreground = Res("Text");

        var root = new Grid { Margin = new Thickness(16) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Sayfalar
        var left = new StackPanel();
        left.Children.Add(Header("SAYFALAR"));
        _pageList.Foreground = Foreground;
        _pageList.SelectionChanged += (_, _) => { if (!_loading && _pageList.SelectedIndex >= 0) { _page = _pageList.SelectedIndex; _selected = null; Refresh(); } };
        left.Children.Add(_pageList);
        var pageButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        pageButtons.Children.Add(Small("Ekle", AddPage));
        pageButtons.Children.Add(Small("Sil", RemovePage));
        pageButtons.Children.Add(Small("↑", () => MovePage(-1)));
        pageButtons.Children.Add(Small("↓", () => MovePage(1)));
        left.Children.Add(pageButtons);
        left.Children.Add(new TextBlock { Text = "Sayfa adı", Foreground = Res("SubText"), FontSize = 12, Margin = new Thickness(0, 14, 0, 4) });
        StyleInput(_pageTitle);
        _pageTitle.TextChanged += (_, _) =>
        {
            if (_loading || string.IsNullOrWhiteSpace(_pageTitle.Text)) return;
            _pages[_page] = _pages[_page] with { Title = _pageTitle.Text.Trim() };
            _dirty = true;
            RefreshPages();
        };
        left.Children.Add(_pageTitle);
        left.Children.Add(new TextBlock { Text = "Bu programlar öndeyken aç", Foreground = Res("SubText"), FontSize = 12, Margin = new Thickness(0, 14, 0, 4), TextWrapping = TextWrapping.Wrap });
        StyleInput(_pageApps);
        _pageApps.TextChanged += (_, _) =>
        {
            if (_loading) return;
            var apps = _pageApps.Text.Split([',', '\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _pages[_page] = _pages[_page] with { Apps = apps.Count == 0 ? null : apps };
            _dirty = true;
        };
        left.Children.Add(_pageApps);
        var pick = Small("Açık programlardan seç", () => { });
        pick.Margin = new Thickness(0, 6, 0, 0);
        pick.Click += (_, _) => PickRunningApp(pick);
        left.Children.Add(pick);
        root.Children.Add(Card(left));

        // Önizleme
        var center = new DockPanel();
        DockPanel.SetDock(_props, Dock.Bottom);
        center.Children.Add(_props);
        for (int i = 0; i < Columns; i++) _preview.ColumnDefinitions.Add(new ColumnDefinition());
        center.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _preview });
        var c = Card(center);
        c.Margin = new Thickness(12, 0, 12, 0);
        Grid.SetColumn(c, 1);
        root.Children.Add(c);

        // Galeri
        var g = Card(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _gallery });
        Grid.SetColumn(g, 2);
        root.Children.Add(g);

        var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetRow(bottom, 1);
        Grid.SetColumnSpan(bottom, 3);
        var save = new Button { Content = "Kaydet", MinWidth = 100, Style = (Style?)TryFindResource("Btn") };
        save.Click += (_, _) => { if (Save()) Close(); };
        var cancel = new Button { Content = "Vazgeç", MinWidth = 90, IsCancel = true, Margin = new Thickness(0, 0, 8, 0), Style = (Style?)TryFindResource("GhostBtn") };
        cancel.Click += (_, _) => Close();
        var reset = new Button { Content = "Hazır panele dön", Margin = new Thickness(0, 0, 8, 0), Style = (Style?)TryFindResource("GhostBtn") };
        reset.Click += (_, _) => ResetToTemplate();
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(reset);
        right.Children.Add(cancel);
        right.Children.Add(save);
        DockPanel.SetDock(right, Dock.Right);
        bottom.Children.Add(right);
        _hint.Foreground = Res("SubText");
        bottom.Children.Add(_hint);
        root.Children.Add(bottom);
        Content = root;

        Load();
        BuildGallery();
        Closing += (_, e) =>
        {
            if (_dirty && MessageBox.Show(this, "Kaydedilmemiş değişiklikler silinsin mi?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) e.Cancel = true;
        };
    }

    // ---- Veri ----
    void Load()
    {
        var p = _store.Resolve(_profileId);
        _revision = p.Revision;
        SetContent(p.Content);
        _dirty = false;
    }

    void SetContent(DeckProfileContent c)
    {
        _name = c.Name;
        _pages.Clear();
        _pages.AddRange(c.Pages);
        _page = 0;
        _selected = null;
        Refresh();
    }

    bool Save()
    {
        // Sıra bu ekranda belirlenir; önceden kaydedilmiş sabit yerleşimler sırayı geçersiz kılacağı için temizlenir
        var content = new DeckProfileContent { Name = _name, Pages = _pages.Select(p => p with { Layouts = new DeckLayouts() }).ToList() };
        DeckUpdateResult r;
        try { r = _store.Update(_store.Resolve(_profileId).Id, _revision, content); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn("Kaydedilemedi: " + ex.Message); return false; }
        switch (r.Status)
        {
            case DeckUpdateStatus.Ok: _dirty = false; return true;
            case DeckUpdateStatus.Conflict:
                Warn("Panel bu sırada başka bir yerden değişti. Yeniden Kaydet'e basarsanız sizin haliniz geçerli olur.");
                _revision = r.Profile!.Revision;
                return false;
            default: Warn(string.Join("\n", r.Errors.DefaultIfEmpty("Panel kaydedilemedi."))); return false;
        }
    }

    void ResetToTemplate()
    {
        if (MessageBox.Show(this, "Bu paneldeki sayfa ve widget'lar hazır panelle değiştirilsin mi?\n\nKaydet'e basana kadar tablete yansımaz.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        SetContent(DeckTemplates.Default());
        _dirty = true;
    }

    void Warn(string m) => MessageBox.Show(this, m, Title, MessageBoxButton.OK, MessageBoxImage.Warning);

    static string NewId() => Guid.NewGuid().ToString("N")[..12];

    void SetWidgets(List<DeckWidget> w)
    {
        _pages[_page] = _pages[_page] with { Widgets = w };
        _dirty = true;
        Refresh();
    }

    void AddWidget(DeckWidget w)
    {
        var list = _pages[_page].Widgets.ToList();
        if (list.Count >= DeckProfileValidator.MaxWidgetsPerPage) { Warn($"Bir sayfada en çok {DeckProfileValidator.MaxWidgetsPerPage} widget olabilir."); return; }
        list.Add(w);
        _selected = w.Id;
        SetWidgets(list);
    }

    void Change(Func<DeckWidget, DeckWidget> f) => SetWidgets(_pages[_page].Widgets.Select(w => w.Id == _selected ? f(w) : w).ToList());

    void MoveTo(string id, int index)
    {
        var list = _pages[_page].Widgets.ToList();
        int from = list.FindIndex(w => w.Id == id);
        if (from < 0 || index < 0 || index >= list.Count || index == from) return;
        var x = list[from];
        list.RemoveAt(from);
        list.Insert(index, x);
        SetWidgets(list);
    }

    void AddPage()
    {
        if (_pages.Count >= DeckProfileValidator.MaxPages) { Warn($"En çok {DeckProfileValidator.MaxPages} sayfa olabilir."); return; }
        _pages.Add(new DeckPage { Id = NewId(), Title = "Yeni sayfa" });
        _page = _pages.Count - 1;
        _selected = null;
        _dirty = true;
        Refresh();
        _pageTitle.Focus();
        _pageTitle.SelectAll();
    }

    void RemovePage()
    {
        if (_pages.Count == 1) { Warn("Panelde en az bir sayfa olmalı."); return; }
        if (_pages[_page].Widgets.Count > 0 && MessageBox.Show(this, $"'{_pages[_page].Title}' sayfası silinsin mi?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _pages.RemoveAt(_page);
        _page = Math.Min(_page, _pages.Count - 1);
        _selected = null;
        _dirty = true;
        Refresh();
    }

    void PickRunningApp(Button near)
    {
        var menu = new ContextMenu { PlacementTarget = near };
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in System.Diagnostics.Process.GetProcesses())
            using (p)
                try { if (p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId) names.Add(p.ProcessName); } catch (InvalidOperationException) { }
        foreach (var n in names)
        {
            var item = new MenuItem { Header = n.Replace("_", "__") };
            item.Click += (_, _) => _pageApps.Text = _pageApps.Text.Trim().Length == 0 ? n : _pageApps.Text.TrimEnd(' ', ',') + ", " + n;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void MovePage(int by)
    {
        int to = _page + by;
        if (to < 0 || to >= _pages.Count) return;
        (_pages[_page], _pages[to]) = (_pages[to], _pages[_page]);
        _page = to;
        _dirty = true;
        Refresh();
    }

    // ---- Çizim ----
    void Refresh()
    {
        _loading = true;
        _pageTitle.Text = _pages[_page].Title;
        _pageApps.Text = string.Join(", ", _pages[_page].Apps ?? []);
        _loading = false;
        RefreshPages();
        RefreshPreview();
        RefreshProps();
        _hint.Text = "Sağdan ekle, ortada sürükleyerek sırala. Telefonda aynı sıra 4 sütuna dizilir.";
    }

    void RefreshPages()
    {
        _loading = true;
        _pageList.ItemsSource = _pages.Select(p => p.Apps is { Count: > 0 } ? p.Title + "  ⇄" : p.Title).ToList();
        _pageList.SelectedIndex = _page;
        _loading = false;
    }

    /// <summary>Widget'ları sırayla satırlara dizer (Android'deki otomatik yerleşimle aynı kural).</summary>
    public static List<(DeckWidget Widget, int Column, int Row, int Rows)> Pack(IEnumerable<DeckWidget> widgets, int columns)
    {
        var r = new List<(DeckWidget, int, int, int)>();
        int col = 0, row = 0, line = 1;
        foreach (var w in widgets)
        {
            int span = Math.Min(w.EffectiveSpan, columns);
            if (col + span > columns) { col = 0; row += line; line = 1; }
            int rows = DeckWidgetTypes.Rows(w.Type, columns);
            line = Math.Max(line, rows);
            r.Add((w, col, row, rows));
            col += span;
        }
        return r;
    }

    void RefreshPreview()
    {
        _preview.Children.Clear();
        _preview.RowDefinitions.Clear();
        var widgets = _pages[_page].Widgets;
        var placed = Pack(widgets, Columns);
        for (int i = 0; i < Math.Max(1, placed.Select(p => p.Row + p.Rows).DefaultIfEmpty(1).Max()); i++) _preview.RowDefinitions.Add(new RowDefinition { Height = new GridLength(74) });
        if (widgets.Count == 0)
        {
            var empty = new TextBlock { Text = "Bu sayfa boş. Sağdaki listeden ekle.", Foreground = Res("SubText"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumnSpan(empty, Columns);
            _preview.Children.Add(empty);
            return;
        }
        for (int i = 0; i < placed.Count; i++)
        {
            var (w, col, row, rows) = placed[i];
            int index = i;
            var tile = Tile(w);
            Grid.SetColumn(tile, col);
            Grid.SetRow(tile, row);
            Grid.SetRowSpan(tile, rows);
            Grid.SetColumnSpan(tile, w.EffectiveSpan);
            tile.MouseLeftButtonDown += (_, e) =>
            {
                _dragStart = e.GetPosition(this);
                if (_selected == w.Id) return;
                _selected = w.Id;
                foreach (Border b in _preview.Children.OfType<Border>()) b.BorderBrush = Res(ReferenceEquals(b, tile) ? "Blue" : "CardBorder");
                RefreshProps();
            };
            tile.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                var d = e.GetPosition(this) - _dragStart;
                if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                DragDrop.DoDragDrop(tile, new DataObject("myg-widget", w.Id), DragDropEffects.Move);
            };
            tile.AllowDrop = true;
            tile.Drop += (_, e) => { if (e.Data.GetData("myg-widget") is string id) { e.Handled = true; Dispatcher.BeginInvoke(() => MoveTo(id, index)); } };
            _preview.Children.Add(tile);
        }
    }

    Border Tile(DeckWidget w)
    {
        var (title, icon, color, image) = Look(w);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(IconView(icon, color, image, 22));
        sp.Children.Add(new TextBlock { Text = title, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(2, 5, 2, 0) });
        return new Border
        {
            Background = Res("SurfaceElevated"), BorderBrush = Res(w.Id == _selected ? "Blue" : "CardBorder"), BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8), Margin = new Thickness(3), Child = sp, Cursor = Cursors.Hand, ToolTip = title,
        };
    }

    (string Title, string Icon, Color Color, string? Image) Look(DeckWidget w)
    {
        var blue = ((SolidColorBrush)Res("Blue")).Color;
        if (w.Type != DeckWidgetTypes.Action) return (string.IsNullOrEmpty(w.Title) ? DeckWidgetTypes.Label(w.Type) : w.Title, w.Type == DeckWidgetTypes.Media ? "music" : w.Type, blue, null);
        if (DeckCatalog.Find(w.Action) is { } a) return (string.IsNullOrEmpty(w.Title) ? a.Title : w.Title, a.Id, (Color)ColorConverter.ConvertFromString(a.Color), null);
        var s = _shortcuts.Get(w.Action![DeckShortcutStore.ActionPrefix.Length..]);
        return s is null ? (w.Title ?? "Silinmiş kısayol", "app", Colors.Gray, null)
            : (string.IsNullOrEmpty(w.Title) ? s.Title : w.Title, KindIcon(s.Kind), blue, s.Icon);
    }

    static string KindIcon(DeckShortcutKind k) => k switch { DeckShortcutKind.Folder => "folder", DeckShortcutKind.Url => "web", DeckShortcutKind.Keys => "keys", DeckShortcutKind.Text => "text", DeckShortcutKind.Macro => "macro", _ => "app" };

    static FrameworkElement IconView(string icon, Color color, string? image, double size)
    {
        if (image is not null)
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = new MemoryStream(Convert.FromBase64String(image));
                bmp.EndInit();
                return new Image { Source = bmp, Width = size, Height = size };
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or IOException) { }
        var data = DeckCatalog.Icons.TryGetValue(icon, out var p) ? p : DeckCatalog.Icons["app"];
        // Yol 24×24 alanda çizilir; Viewbox sabit alanı ölçekler, böylece simgeler aynı boyda durur
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Fill = new SolidColorBrush(color) });
        return new Viewbox { Width = size, Height = size, Child = canvas };
    }

    void RefreshProps()
    {
        _props.Children.Clear();
        if (_pages[_page].Widgets.FirstOrDefault(w => w.Id == _selected) is not { } w)
        {
            _props.Children.Add(new TextBlock { Text = "Düzenlemek için bir widget seç.", Foreground = Res("SubText"), VerticalAlignment = VerticalAlignment.Center });
            return;
        }
        int index = _pages[_page].Widgets.IndexOf(w);
        _props.Children.Add(PropLabel("Başlık"));
        var title = new TextBox { Text = w.Title ?? "", Width = 150, MaxLength = DeckProfileValidator.MaxTitle, Margin = new Thickness(0, 0, 14, 0), ToolTip = "Boş bırakılırsa hazır ad kullanılır" };
        StyleInput(title);
        title.LostKeyboardFocus += (_, _) =>
        {
            var t = title.Text.Trim();
            var cur = _pages[_page].Widgets.FirstOrDefault(x => x.Id == w.Id);
            if (cur is null || t == (cur.Title ?? "")) return;
            var list = _pages[_page].Widgets.Select(x => x.Id == w.Id ? x with { Title = t.Length == 0 ? null : t } : x).ToList();
            _pages[_page] = _pages[_page] with { Widgets = list };
            _dirty = true;
            RefreshPreview();
        };
        title.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Keyboard.ClearFocus(); } };
        _props.Children.Add(title);

        _props.Children.Add(PropLabel("Genişlik"));
        foreach (var (span, text) in new[] { (1, "Küçük"), (2, "Orta"), (4, "Geniş") })
        {
            var b = Small(text, () => Change(x => x with { Span = span }));
            if (w.EffectiveSpan == span) b.Background = Res("Blue");
            _props.Children.Add(b);
        }
        if (w.Type == DeckWidgetTypes.Timer)
        {
            _props.Children.Add(PropLabel("Süre"));
            foreach (int m in new[] { 1, 5, 10, 25, 45, 60 })
            {
                var b = Small($"{m} dk", () => Change(x => x with { Minutes = m }));
                if ((w.Minutes ?? 25) == m) b.Background = Res("Blue");
                _props.Children.Add(b);
            }
        }
        if (w.Type == DeckWidgetTypes.Outputs && _outputs is { } outputs)
        {
            _props.Children.Add(PropLabel("Listede göster"));
            foreach (var o in outputs.All()) _props.Children.Add(OutputToggle(outputs, o));
        }
        _props.Children.Add(Small("←", () => MoveTo(w.Id, index - 1)));
        _props.Children.Add(Small("→", () => MoveTo(w.Id, index + 1)));
        var del = Small("Sil", () => { _selected = null; SetWidgets(_pages[_page].Widgets.Where(x => x.Id != w.Id).ToList()); });
        del.Foreground = Res("Red");
        _props.Children.Add(del);
    }

    /// <summary>Çıkışı bütün tabletlerin listesinden gizler; kısayollar gibi hemen kaydedilir.</summary>
    CheckBox OutputToggle(Deck.Commands.DeckOutputs outputs, Deck.Commands.DeckOutput o)
    {
        var box = new CheckBox
        {
            Content = new TextBlock { Text = o.Name }, IsChecked = !outputs.IsHidden(o.Id), Foreground = Foreground, Margin = new Thickness(0, 4, 14, 4),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Hemen uygulanır. Gizlenen çıkış kullanımdayken yine görünür.",
        };
        box.Click += (_, _) =>
        {
            try { outputs.SetHidden(o.Id, box.IsChecked != true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn("Kaydedilemedi: " + ex.Message); }
            box.IsChecked = !outputs.IsHidden(o.Id);
        };
        return box;
    }

    void BuildGallery()
    {
        _gallery.Children.Clear();
        _gallery.Children.Add(Header("KISAYOL OLUŞTUR"));
        var add = new WrapPanel();
        add.Children.Add(Small("Uygulama", AddApp));
        add.Children.Add(Small("Klasör", AddFolder));
        add.Children.Add(Small("Web adresi", () => AddTyped(DeckShortcutKind.Url, "Web adresi", "https://")));
        add.Children.Add(Small("Tuşlar", () => AddTyped(DeckShortcutKind.Keys, "Tuş birleşimi (ör. Ctrl+Shift+M)", "Ctrl+")));
        add.Children.Add(Small("Hazır metin", () => AddTyped(DeckShortcutKind.Text, "Yazılacak metin", "")));
        add.Children.Add(Small("Çoklu işlem", AddMacro));
        _gallery.Children.Add(add);
        foreach (var s in _shortcuts.GetAll())
        {
            var row = new DockPanel();
            var x = Small("×", () => RemoveShortcut(s));
            x.ToolTip = "Kısayolu PC'den sil";
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
            row.Children.Add(Item(s.Title, KindIcon(s.Kind), ((SolidColorBrush)Res("Blue")).Color, s.Icon, () => AddShortcutWidget(s), s.Kind == DeckShortcutKind.Macro ? string.Join(" → ", s.Steps!.Select(StepName)) : s.Target));
            _gallery.Children.Add(row);
        }

        _gallery.Children.Add(Header("WIDGET'LAR"));
        foreach (var t in new[] { DeckWidgetTypes.Clipboard, DeckWidgetTypes.Mixer, DeckWidgetTypes.Outputs, DeckWidgetTypes.Media, DeckWidgetTypes.Volume, DeckWidgetTypes.Mic, DeckWidgetTypes.Brightness, DeckWidgetTypes.Clock, DeckWidgetTypes.Timer, DeckWidgetTypes.Stopwatch,
                     DeckWidgetTypes.Cpu, DeckWidgetTypes.Gpu, DeckWidgetTypes.Ram, DeckWidgetTypes.Disk, DeckWidgetTypes.Network, DeckWidgetTypes.Storage, DeckWidgetTypes.Process, DeckWidgetTypes.Uptime, DeckWidgetTypes.Battery })
            _gallery.Children.Add(Item(DeckWidgetTypes.Label(t), t == DeckWidgetTypes.Media ? "music" : t, ((SolidColorBrush)Res("Blue")).Color, null, () => AddWidget(new DeckWidget { Id = NewId(), Type = t })));

        foreach (var cat in DeckCatalog.Actions.GroupBy(a => a.Category))
        {
            _gallery.Children.Add(Header(cat.Key.ToUpper(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))));
            foreach (var a in cat)
                _gallery.Children.Add(Item(a.Title, a.Id, (Color)ColorConverter.ConvertFromString(a.Color), null,
                    () => AddWidget(new DeckWidget { Id = NewId(), Type = DeckWidgetTypes.Action, Action = a.Id }), a.Keys is { } k && !k.StartsWith("Media", StringComparison.Ordinal) && !k.StartsWith("Volume", StringComparison.Ordinal) ? k : null));
        }
    }

    // ---- Kısayollar ----
    void AddShortcutWidget(DeckShortcut s) => AddWidget(new DeckWidget { Id = NewId(), Type = DeckWidgetTypes.Action, Action = DeckShortcutStore.ActionPrefix + s.Id });

    void AddShortcut(DeckShortcutKind kind, string title, string target, List<string>? steps = null)
    {
        var s = new DeckShortcut
        {
            Id = NewId(), Title = title.Length > DeckProfileValidator.MaxTitle ? title[..DeckProfileValidator.MaxTitle] : title, Kind = kind, Target = target, Steps = steps,
            Icon = kind is DeckShortcutKind.App or DeckShortcutKind.Folder ? DeckShortcutStore.ExtractIcon(target) : null,
        };
        try { _shortcuts.Add(s); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) { Warn(ex.Message); return; }
        BuildGallery();
        AddShortcutWidget(s);
    }

    void AddApp()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Uygulama ya da dosya seç", DereferenceLinks = false,   // .lnk olduğu gibi saklanır: parametreleri korunur
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Filter = "Uygulamalar ve kısayollar|*.exe;*.lnk;*.url|Tüm dosyalar|*.*",
        };
        if (dlg.ShowDialog(this) == true) AddShortcut(DeckShortcutKind.App, Path.GetFileNameWithoutExtension(dlg.FileName), dlg.FileName);
    }

    void AddFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Klasör seç" };
        if (dlg.ShowDialog(this) != true) return;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(dlg.FolderName));
        AddShortcut(DeckShortcutKind.Folder, name.Length == 0 ? dlg.FolderName : name, dlg.FolderName);
    }

    void AddTyped(DeckShortcutKind kind, string label, string initial)
    {
        var dlg = new Window { Owner = this, Title = "Kısayol ekle", Width = 400, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Background, Foreground = Foreground };
        var name = new TextBox { MaxLength = DeckProfileValidator.MaxTitle };
        bool multi = kind == DeckShortcutKind.Text;
        var target = new TextBox { Text = initial, MaxLength = multi ? 2000 : 1024, AcceptsReturn = multi, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multi ? 90 : 0 };
        StyleInput(name);
        StyleInput(target);
        var error = new TextBlock { Foreground = Res("Red"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        var ok = new Button { Content = "Ekle", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 90, Margin = new Thickness(0, 14, 0, 0), Style = (Style?)TryFindResource("Btn") };
        ok.Click += (_, _) =>
        {
            error.Text = DeckShortcutStore.Validate(new DeckShortcut { Id = "x", Title = name.Text.Trim(), Kind = kind, Target = multi ? target.Text : target.Text.Trim() }) ?? "";
            if (error.Text.Length == 0) dlg.DialogResult = true;
        };
        var sp = new StackPanel { Margin = new Thickness(18) };
        foreach (var x in new UIElement[] { PropLabel("Ad"), name, PropLabel(label), target, error, ok }) sp.Children.Add(x);
        dlg.Content = sp;
        dlg.Loaded += (_, _) => name.Focus();
        if (dlg.ShowDialog() == true) AddShortcut(kind, name.Text.Trim(), multi ? target.Text : target.Text.Trim());
    }

    string StepName(string step) => step.StartsWith(DeckShortcutStore.WaitPrefix, StringComparison.Ordinal) ? $"{int.Parse(step[DeckShortcutStore.WaitPrefix.Length..]) / 1000.0:0.#} sn bekle"
        : step.StartsWith(DeckShortcutStore.ActionPrefix, StringComparison.Ordinal) ? _shortcuts.Get(step[DeckShortcutStore.ActionPrefix.Length..])?.Title ?? "Silinmiş kısayol"
        : DeckCatalog.Find(step) is { } a ? $"{a.Title} ({a.Category})" : step;

    /// <summary>Tek düğmeyle sırayla çalışacak adımlar: kısayollar, hazır eylemler ve beklemeler.</summary>
    void AddMacro()
    {
        var dlg = new Window { Owner = this, Title = "Çoklu işlem", Width = 460, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = Background, Foreground = Foreground };
        var name = new TextBox { MaxLength = DeckProfileValidator.MaxTitle };
        StyleInput(name);
        var steps = new List<string>();
        var list = new ListBox { Background = Res("Bg"), Foreground = Foreground, BorderBrush = Res("CardBorder"), Margin = new Thickness(0, 0, 0, 8) };
        void Show(int select) { list.ItemsSource = steps.Select((s, i) => $"{i + 1}. {StepName(s)}").ToList(); list.SelectedIndex = Math.Min(select, steps.Count - 1); }
        var ids = _shortcuts.GetAll().Where(s => s.Kind != DeckShortcutKind.Macro).Select(s => DeckShortcutStore.ActionPrefix + s.Id)
            .Concat(DeckCatalog.Actions.Where(a => !a.Confirm).Select(a => a.Id)).ToList();
        var choose = new ComboBox { ItemsSource = ids.Select(StepName).ToList(), SelectedIndex = 0, MinWidth = 230, Margin = new Thickness(0, 0, 6, 6) };
        void Add(string s) { if (steps.Count < DeckShortcutStore.MaxSteps) { steps.Add(s); Show(steps.Count - 1); } }
        void Move(int by)
        {
            int i = list.SelectedIndex, to = i + by;
            if (i < 0 || to < 0 || to >= steps.Count) return;
            (steps[i], steps[to]) = (steps[to], steps[i]);
            Show(to);
        }
        var tools = new WrapPanel();
        tools.Children.Add(choose);
        tools.Children.Add(Small("Adım ekle", () => { if (choose.SelectedIndex >= 0) Add(ids[choose.SelectedIndex]); }));
        tools.Children.Add(Small("1 sn bekle", () => Add(DeckShortcutStore.WaitPrefix + "1000")));
        tools.Children.Add(Small("5 sn bekle", () => Add(DeckShortcutStore.WaitPrefix + "5000")));
        tools.Children.Add(Small("↑", () => Move(-1)));
        tools.Children.Add(Small("↓", () => Move(1)));
        tools.Children.Add(Small("Sil", () => { if (list.SelectedIndex is >= 0 and var i) { steps.RemoveAt(i); Show(i); } }));
        var error = new TextBlock { Foreground = Res("Red"), TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "Oluştur", HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 90, Margin = new Thickness(0, 10, 0, 0), Style = (Style?)TryFindResource("Btn") };
        ok.Click += (_, _) =>
        {
            error.Text = DeckShortcutStore.Validate(new DeckShortcut { Id = "x", Title = name.Text.Trim(), Kind = DeckShortcutKind.Macro, Steps = steps }) ?? "";
            if (error.Text.Length == 0) dlg.DialogResult = true;
        };
        var top = new StackPanel();
        foreach (var x in new UIElement[] { PropLabel("Ad (ör. İşe başla)"), name, PropLabel("Adımlar yukarıdan aşağı çalışır. Uygulama ve klasörleri önce kısayol olarak ekleyin.") }) top.Children.Add(x);
        var bottom = new StackPanel();
        foreach (var x in new UIElement[] { tools, error, ok }) bottom.Children.Add(x);
        var dock = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(bottom);
        dock.Children.Add(list);
        dlg.Content = dock;
        dlg.Loaded += (_, _) => name.Focus();
        if (dlg.ShowDialog() == true) AddShortcut(DeckShortcutKind.Macro, name.Text.Trim(), "", steps);
    }

    void RemoveShortcut(DeckShortcut s)
    {
        if (MessageBox.Show(this, $"'{s.Title}' kısayolu silinsin mi? Panellerdeki düğmesi çalışmaz olur.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { _shortcuts.Remove(s.Id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn(ex.Message); return; }
        BuildGallery();
        RefreshPreview();
    }

    // ---- Küçük parçalar ----
    Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
    void StyleInput(TextBox t) { if (TryFindResource("Input") is Style s) t.Style = s; }
    Border Card(UIElement child) => new() { Background = Res("Card"), BorderBrush = Res("CardBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Child = child };
    TextBlock Header(string text) => new() { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Res("SubText"), Margin = new Thickness(0, _gallery.Children.Count == 0 ? 0 : 16, 0, 7) };
    TextBlock PropLabel(string text) => new() { Text = text, Foreground = Res("SubText"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };

    Button Small(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6), Style = (Style?)TryFindResource("GhostBtn") };
        b.Click += (_, _) => click();
        return b;
    }

    Button Item(string title, string icon, Color color, string? image, Action click, string? tip = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Width = 175 };
        sp.Children.Add(IconView(icon, color, image, 18));
        sp.Children.Add(new TextBlock { Text = title, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 145 });
        var b = new Button { Content = sp, Margin = new Thickness(0, 0, 0, 4), ToolTip = tip, HorizontalAlignment = HorizontalAlignment.Left, Style = (Style?)TryFindResource("GhostBtn") };
        b.Click += (_, _) => click();
        return b;
    }
}
