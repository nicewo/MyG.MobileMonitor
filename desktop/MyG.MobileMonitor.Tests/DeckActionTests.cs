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
            if (a.Keys is not null) Assert.True(KeyCombo.TryParseSequence(a.Keys, out _), a.Keys);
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
        Assert.Contains(p.Content.Pages, x => x.Apps?.Contains("chrome") == true);
        Save(DeckTemplates.V2());
        Assert.Contains(new DeckProfileStore(f).Get("default")!.Content.Pages, x => x.Id == "app-isp");
        Save(DeckTemplates.V3());
        Assert.Contains("NewISPSoft", new DeckProfileStore(f).Get("default")!.Content.Pages.First(x => x.Id == "app-isp").Apps!);
        Save(DeckTemplates.V4());
        var pages = new DeckProfileStore(f).Get("default")!.Content.Pages;
        Assert.Equal(["volume", "media", "outputs", "mixer"], pages.Single(x => x.Id == "audio").Widgets.Select(w => w.Type));
        Assert.Single(pages.SelectMany(x => x.Widgets), w => w.Type == "mixer");      // Araçlar'dan taşındı, iki kez görünmez
        var mine = DeckTemplates.V4();
        mine.Pages[0].Widgets.RemoveAt(0);
        Save(mine);
        Assert.DoesNotContain(new DeckProfileStore(f).Get("default")!.Content.Pages, x => x.Id == "audio");
        Save(DeckTemplates.V1() with { Name = "Benim" });
        Assert.DoesNotContain(new DeckProfileStore(f).Get("default")!.Content.Pages, x => x.Id == "clipboard");
    }

    [Theory]
    [InlineData("Ctrl+K Ctrl+C", 2)] [InlineData("Ctrl + Shift + M", 1)] [InlineData("Ctrl+K merhaba", 0)] [InlineData("A B C D E", 0)]
    public void Key_sequences_parse(string text, int count)
    {
        Assert.Equal(count > 0, KeyCombo.TryParseSequence(text, out var k));
        if (count > 0) Assert.Equal(count, k.Count);
    }

    [Fact]
    public void Macro_steps_are_validated()
    {
        static bool Ok(params string[] steps) => DeckShortcutStore.Validate(new DeckShortcut { Id = "a", Title = "İşe başla", Kind = DeckShortcutKind.Macro, Steps = [.. steps] }) is null;
        Assert.True(Ok("shortcut:x", "wait:1000", "win.desktop"));
        Assert.False(Ok());
        Assert.False(Ok("power.shutdown"));                     // onay isteyen eylem zincire giremez
        Assert.False(Ok("wait:0"));
        Assert.False(Ok("wait:999999"));
        Assert.False(Ok("cmd /c del"));
        Assert.False(Ok(Enumerable.Repeat("win.desktop", 21).ToArray()));
    }

    [Fact]
    public void Macro_with_deleted_or_nested_macro_step_fails_before_running()
    {
        var s = new DeckShortcutStore(_dir.File("m.json"));
        s.Add(new DeckShortcut { Id = "m1", Title = "A", Kind = DeckShortcutKind.Macro, Steps = ["shortcut:yok"] });
        s.Add(new DeckShortcut { Id = "m2", Title = "B", Kind = DeckShortcutKind.Macro, Steps = ["shortcut:m1"] });
        var x = new DeckCommandExecutor(s);
        Assert.Throws<InvalidOperationException>(() => x.Execute(new("shortcut:m1")));
        Assert.Throws<InvalidOperationException>(() => x.Execute(new("shortcut:m2")));
        Assert.Equal(["shortcut:yok"], new DeckShortcutStore(_dir.File("m.json")).Get("m1")!.Steps!);
    }

    [Fact]
    public void Foreground_app_ignores_brief_switches_and_shell_windows()
    {
        string? now = "chrome";
        var seen = new List<string>();
        using var f = new ForegroundApp(() => now, poll: false);
        f.Changed += seen.Add;
        void T(string? p, int n = 1) { now = p; for (int i = 0; i < n; i++) f.Tick(); }
        T("chrome", 3); T("explorer"); T("chrome", 2); T("SearchHost", 5); T(null, 2); T("devenv", 2);
        Assert.Equal(["chrome", "devenv"], seen);
    }

    [Theory]
    [InlineData("set:chrome", 30.0, "mixer.set")] [InlineData("mute:chrome", null, "mixer.mute")] [InlineData("solo:chrome", null, "mixer.solo")] [InlineData("set:chrome", null, null)] [InlineData("solo:chrome\n", null, null)]
    [InlineData("run", 1.0, null)] [InlineData("set:a/b", 10.0, null)]
    public void Mixer_commands_are_resolved(string command, double? value, string? action)
    {
        var c = DeckCommand.Resolve(new DeckWidget { Id = "w", Type = "mixer" }, command, value);
        Assert.Equal(action, c?.Action);
        if (c is not null) Assert.Equal("chrome", c.Target);
    }

    [Theory]
    [InlineData("outputs", "select:{0.0.0.00000000}.{3f2a1b4c-0000-4d5e-8f90-aabbccddeeff}", true)] [InlineData("mixer", "select:{0.0.0.00000000}.{3f2a1b4c-0000-4d5e-8f90-aabbccddeeff}", false)]
    [InlineData("outputs", "select:", false)] [InlineData("outputs", @"select:C:\x.exe", false)] [InlineData("outputs", "mute:chrome", false)]
    public void Output_commands_are_resolved(string type, string command, bool ok)
    {
        var c = DeckCommand.Resolve(new DeckWidget { Id = "w", Type = type }, command, null);
        Assert.Equal(ok ? new DeckCommand("output.select", null, command["select:".Length..]) : null, c);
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
