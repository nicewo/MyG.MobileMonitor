using MyG.MobileMonitor.Deck;
using MyG.MobileMonitor.Deck.Commands;
using MyG.MobileMonitor.Deck.Telemetry;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class DeckActionTests : IDisposable
{
    readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Catalog_ids_are_unique_and_every_key_combo_and_icon_is_valid()
    {
        Assert.Equal(DeckCatalog.Actions.Count, DeckCatalog.Actions.Select(a => a.Id).Distinct().Count());
        foreach (var a in DeckCatalog.Actions)
        {
            Assert.True(DeckCatalog.Icons.ContainsKey(a.Id), a.Id);
            if (a.Keys is not null) Assert.True(KeyCombo.TryParse(a.Keys, out _), a.Keys);
        }
        foreach (var path in DeckCatalog.Icons.Values) Assert.False(System.Windows.Media.Geometry.Parse(path).IsEmpty());
    }

    [Fact]
    public void Default_template_is_valid_and_fits_subscription_limit()
    {
        var c = DeckTemplates.Default();
        Assert.Empty(DeckProfileValidator.Validate(c));
        foreach (var p in c.Pages)
            Assert.True(p.Widgets.SelectMany(w => TelemetryMetrics.ForWidget(w.Type)).Distinct().Count() <= 32, p.Title);
    }

    [Theory]
    [InlineData("Ctrl+Shift+M", new[] { 0x11, 0x10, 0x4D })] [InlineData("F11", new[] { 0x7A })] [InlineData("win+.", new[] { 0x5B, 0xBE })]
    public void Key_combos_parse(string text, int[] codes)
    {
        Assert.True(KeyCombo.TryParse(text, out var k));
        Assert.Equal(codes, k.Codes.Select(c => (int)c));
    }

    [Theory]
    [InlineData("")] [InlineData("Ctrl")] [InlineData("Ctrl+")] [InlineData("A+B")] [InlineData("Ctrl+Ctrl+A")] [InlineData("F25")] [InlineData("Ctrl+ş")]
    public void Invalid_key_combos_are_rejected(string text) => Assert.False(KeyCombo.TryParse(text, out _));

    [Theory]
    [InlineData(DeckShortcutKind.Url, "https://ornek.com/a?b=1", true)] [InlineData(DeckShortcutKind.Url, "file:///C:/x.exe", false)]
    [InlineData(DeckShortcutKind.App, @"C:\Program Files\x.exe", true)] [InlineData(DeckShortcutKind.App, "x.exe", false)]
    [InlineData(DeckShortcutKind.App, "C:\\x.exe\" /arg", false)] [InlineData(DeckShortcutKind.Keys, "Ctrl+M", true)] [InlineData(DeckShortcutKind.Keys, "merhaba", false)]
    public void Shortcut_targets_are_validated(DeckShortcutKind kind, string target, bool ok) =>
        Assert.Equal(ok, DeckShortcutStore.Validate(new DeckShortcut { Id = "a", Title = "A", Kind = kind, Target = target }) is null);

    [Fact]
    public void Shortcuts_persist_and_can_be_removed()
    {
        var f = _dir.File("deck-shortcuts.json");
        new DeckShortcutStore(f).Add(new DeckShortcut { Id = "a", Title = "Not", Kind = DeckShortcutKind.Url, Target = "https://ornek.com" });
        var s = new DeckShortcutStore(f);
        Assert.Equal("Not", s.Get("a")!.Title);
        s.Remove("a");
        Assert.Empty(new DeckShortcutStore(f).GetAll());
    }

    [Fact]
    public void Untouched_empty_default_profile_is_upgraded_but_edited_one_is_kept()
    {
        var f = _dir.File("deck-profiles.json");
        string Old(int rev) => """{"schemaVersion":1,"profiles":[{"id":"default","revision":REV,"updatedUtc":"2026-12-01T00:00:00+00:00","content":{"name":"Varsayılan","pages":[{"id":"main","title":"Ana sayfa","widgets":[],"layouts":{}}]}}]}""".Replace("REV", rev.ToString());
        File.WriteAllText(f, Old(1));
        var p = new DeckProfileStore(f).Get("default")!;
        Assert.Equal(2, p.Revision);
        Assert.NotEmpty(p.Content.Pages[0].Widgets);
        File.WriteAllText(f, Old(3));
        Assert.Empty(new DeckProfileStore(f).Get("default")!.Content.Pages[0].Widgets);
    }

    [Fact]
    public void Unedited_previous_template_gets_the_new_pages_but_edited_one_is_kept()
    {
        var f = _dir.File("deck-profiles.json");
        void Save(DeckProfileContent c) => File.WriteAllText(f, System.Text.Json.JsonSerializer.Serialize(new { schemaVersion = 1, profiles = new[] { new DeckProfile { Id = "default", Revision = 2, Content = c } } }, DeckProfileStore.JsonOptions));
        Save(DeckTemplates.V1());
        var p = new DeckProfileStore(f).Get("default")!;
        Assert.Equal(3, p.Revision);
        Assert.Contains(p.Content.Pages, x => x.Id == "clipboard");
        Save(DeckTemplates.V1() with { Name = "Benim" });
        Assert.DoesNotContain(new DeckProfileStore(f).Get("default")!.Content.Pages, x => x.Id == "clipboard");
    }

    [Fact]
    public void Clipboard_history_keeps_recent_unique_texts()
    {
        using var h = new ClipboardHistory();
        for (int i = 0; i < 15; i++) h.Add("m" + i);
        h.Add("  ");
        h.Add(new string('x', ClipboardHistory.MaxChars + 1));
        h.Add("m10");
        Assert.Equal(ClipboardHistory.MaxItems, h.Items.Count);
        Assert.Equal(["m10", "m14", "m13"], h.Items.Take(3).Select(x => x.Text));
        Assert.Throws<InvalidOperationException>(() => h.Paste(99999));
    }

    [Theory]
    [InlineData(false, false, false, true)] [InlineData(true, false, true, false)] [InlineData(false, true, false, false)] [InlineData(false, true, true, true)]
    public void Quiet_update_never_interrupts(bool streaming, bool tabletOpen, bool night, bool ok) => Assert.Equal(ok, Controller.CanUpdateQuietly(streaming, tabletOpen, night));

    [Fact]
    public void Action_widget_requires_known_action()
    {
        static int Errors(DeckWidget w) => DeckProfileValidator.Validate(new DeckProfileContent { Name = "P", Pages = [new DeckPage { Id = "a", Title = "A", Widgets = [w] }] }).Count;
        Assert.Equal(0, Errors(new() { Id = "w", Type = "action", Action = "win.desktop" }));
        Assert.Equal(0, Errors(new() { Id = "w", Type = "action", Action = "shortcut:abc" }));
        Assert.Equal(1, Errors(new() { Id = "w", Type = "action", Action = "cmd /c del" }));
        Assert.Equal(1, Errors(new() { Id = "w", Type = "action" }));
        Assert.Equal(1, Errors(new() { Id = "w", Type = "cpu", Action = "win.desktop" }));
        Assert.Equal(1, Errors(new() { Id = "w", Type = "cpu", Span = 3 }));
        Assert.Equal(1, Errors(new() { Id = "w", Type = "timer", Minutes = 0 }));
    }

    [Theory]
    [InlineData("1.0.53", "1.0.58", true)] [InlineData("1.0.58", "1.0.58", false)] [InlineData("1.0.100", "1.0.58", false)] [InlineData("test", "1.0.58", false)]
    public void Tablet_app_version_is_compared_numerically(string current, string available, bool older) => Assert.Equal(older, Controller.IsOlder(current, available));

    [Fact]
    public void Editor_packs_widgets_left_to_right()
    {
        DeckWidget W(string t) => new() { Id = t, Type = t };
        var r = DeckEditorWindow.Pack([W("media"), W("cpu"), W("volume"), W("mic")], 8);
        Assert.Equal([(0, 0), (4, 0), (0, 1), (4, 1)], r.Select(x => (x.Column, x.Row)));
        Assert.Equal([(0, 0, 2), (0, 2, 1)], DeckEditorWindow.Pack([W("clipboard"), W("cpu")], 8).Select(x => (x.Column, x.Row, x.Rows)));
        Assert.Equal([(0, 0, 3), (0, 3, 1)], DeckEditorWindow.Pack([W("clipboard"), W("cpu")], 4).Select(x => (x.Column, x.Row, x.Rows)));
    }
}
