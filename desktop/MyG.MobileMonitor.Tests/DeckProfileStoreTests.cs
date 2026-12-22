using MyG.MobileMonitor.Deck;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class DeckProfileStoreTests : IDisposable
{
    readonly TempDir _dir = new();
    string Path => _dir.File("deck-profiles.json");
    public void Dispose() => _dir.Dispose();

    static DeckProfileContent Content(string name = "P", params DeckWidget[] widgets) => new()
    {
        Name = name,
        Pages = [new DeckPage { Id = "main", Title = "Ana", Widgets = widgets.ToList() }],
    };

    static DeckWidget W(string id, string type = DeckWidgetTypes.Cpu) => new() { Id = id, Type = type };

    [Fact]
    public void Default_profile_always_exists_and_is_persisted()
    {
        var s = new DeckProfileStore(Path);
        var d = Assert.Single(s.GetAll());
        Assert.Equal(DeckProfileStore.DefaultProfileId, d.Id);
        Assert.Equal(1, d.Revision);
        Assert.True(File.Exists(Path));
        Assert.Equal(d.Revision, new DeckProfileStore(Path).Get("default")!.Revision);
        Assert.Contains("\"phonePortrait\"", System.Text.Json.JsonSerializer.Serialize(new DeckLayouts { PhonePortrait = [] }, DeckProfileStore.JsonOptions));
    }

    [Fact]
    public void Update_with_current_revision_increments_and_persists()
    {
        var s = new DeckProfileStore(Path);
        DeckProfile? pushed = null;
        s.Changed += p => pushed = p;
        var r = s.Update("default", 1, Content("Masaüstü", W("cpu1"), W("net1", DeckWidgetTypes.Network)));
        Assert.Equal(DeckUpdateStatus.Ok, r.Status);
        Assert.Equal(2, r.Profile!.Revision);
        Assert.Equal(2, pushed!.Revision);
        var again = new DeckProfileStore(Path).Get("default")!;
        Assert.Equal(2, again.Revision);
        Assert.Equal("Masaüstü", again.Content.Name);
        Assert.Equal(2, again.Content.Pages[0].Widgets.Count);
    }

    [Fact]
    public void Stale_base_revision_is_rejected_with_current_profile()
    {
        var s = new DeckProfileStore(Path);
        Assert.Equal(DeckUpdateStatus.Ok, s.Update("default", 1, Content("A")).Status);
        bool fired = false;
        s.Changed += _ => fired = true;
        var r = s.Update("default", 1, Content("B"));     // başka istemci araya girdi
        Assert.Equal(DeckUpdateStatus.Conflict, r.Status);
        Assert.Equal(2, r.Profile!.Revision);
        Assert.Equal("A", r.Profile.Content.Name);
        Assert.Equal("A", s.Get("default")!.Content.Name);
        Assert.False(fired);
    }

    public static TheoryData<DeckProfileContent> InvalidContents => new()
    {
        Content("P", W("x", "powershell")),                                 // tip allowlist dışı
        Content("P", W("x"), W("x")),                                        // tekrarlanan kimlik
        Content("P", W("bad id")),                                           // geçersiz kimlik
        Content(""),                                                         // boş ad
        new DeckProfileContent { Name = "P" },                               // sayfa yok
        new DeckProfileContent { Name = "P", Pages = [new DeckPage { Id = "a", Title = "A", Widgets = [W("x")],
            Layouts = new DeckLayouts { PhonePortrait = [new("x", 3, 0, 2, 1)] } }] },          // 4 sütunu aşıyor
        new DeckProfileContent { Name = "P", Pages = [new DeckPage { Id = "a", Title = "A", Widgets = [W("x"), W("y")],
            Layouts = new DeckLayouts { Tablet = [new("x", 0, 0, 2, 2), new("y", 1, 1)] } }] }, // çakışma
        new DeckProfileContent { Name = "P", Pages = [new DeckPage { Id = "a", Title = "A",
            Layouts = new DeckLayouts { Tablet = [new("ghost", 0, 0)] } }] },                    // sayfada olmayan widget
    };

    [Theory]
    [MemberData(nameof(InvalidContents))]
    public void Invalid_content_is_rejected_without_change(DeckProfileContent c)
    {
        var s = new DeckProfileStore(Path);
        var r = s.Update("default", 1, c);
        Assert.Equal(DeckUpdateStatus.Invalid, r.Status);
        Assert.NotEmpty(r.Errors);
        Assert.Equal(1, s.Get("default")!.Revision);
    }

    [Fact]
    public void Valid_layout_per_screen_class_is_accepted()
    {
        var c = new DeckProfileContent { Name = "P", Pages = [new DeckPage { Id = "a", Title = "A", Widgets = [W("x"), W("y", DeckWidgetTypes.Ram)],
            Layouts = new DeckLayouts { PhonePortrait = [new("x", 0, 0, 4, 1), new("y", 0, 1, 2, 2)], Tablet = [new("x", 0, 0, 4, 2), new("y", 4, 0, 4, 2)] } }] };
        Assert.Empty(DeckProfileValidator.Validate(c));
        Assert.Equal(DeckUpdateStatus.Ok, new DeckProfileStore(Path).Update("default", 1, c).Status);
    }

    [Fact]
    public void Create_delete_and_resolve_fall_back_to_default()
    {
        var s = new DeckProfileStore(Path);
        var created = s.Create(Content("Oyun"));
        Assert.Equal(DeckUpdateStatus.Ok, created.Status);
        var id = created.Profile!.Id;
        Assert.Equal("Oyun", s.Resolve(id).Content.Name);
        Assert.Throws<InvalidOperationException>(() => s.Delete("default"));
        Assert.True(s.Delete(id));
        Assert.Equal("default", s.Resolve(id).Id);
        Assert.Equal("default", s.Resolve(null).Id);
        Assert.Equal(DeckUpdateStatus.NotFound, s.Update(id, 1, Content()).Status);
    }

    [Fact]
    public void Returned_profiles_are_independent_copies()
    {
        var s = new DeckProfileStore(Path);
        s.Get("default")!.Content.Pages.Clear();
        Assert.NotEmpty(s.Get("default")!.Content.Pages);
    }

    [Fact]
    public void Corrupt_file_is_backed_up_not_overwritten()
    {
        File.WriteAllText(Path, "{ bozuk");
        var s = new DeckProfileStore(Path);
        Assert.NotNull(s.LoadWarning);
        Assert.Equal("default", s.Resolve(null).Id);
        Assert.Equal("{ bozuk", File.ReadAllText(Path));
        Assert.Single(Directory.GetFiles(_dir.Path, "deck-profiles.json.bad-*"));
    }
}
