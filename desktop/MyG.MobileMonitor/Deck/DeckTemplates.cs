namespace MyG.MobileMonitor.Deck;

/// <summary>Hazır paneller. Yeni kurulumda ve hiç düzenlenmemiş boş profilde <see cref="Default"/> kullanılır.</summary>
public static class DeckTemplates
{
    public static DeckProfileContent Default()
    {
        var c = V1();
        DeckWidget A(string id, string action) => new() { Id = id, Type = DeckWidgetTypes.Action, Action = action };
        c.Pages.Insert(1, new DeckPage
        {
            Id = "clipboard", Title = "Pano",
            Widgets =
            [
                new() { Id = "c1", Type = DeckWidgetTypes.Clipboard },
                A("c2", "edit.copy"), A("c3", "edit.paste"), A("c4", "edit.cut"), A("c5", "edit.selectAll"),
                A("c6", "edit.undo"), A("c7", "edit.redo"), A("c8", "edit.save"), A("c9", "win.clipboard"),
            ],
        });
        return c;
    }

    /// <summary>Önceki sürümlerin hazır paneli. Kayıtlı profil bununla birebir aynıysa kullanıcı düzenlememiştir ve yenisiyle değişir.</summary>
    public static DeckProfileContent V1()
    {
        int n = 0;
        DeckWidget W(string type) => new() { Id = $"w{++n}", Type = type };
        DeckWidget A(string action) => new() { Id = $"w{++n}", Type = DeckWidgetTypes.Action, Action = action };
        DeckWidget T(int minutes, string title) => new() { Id = $"w{++n}", Type = DeckWidgetTypes.Timer, Minutes = minutes, Title = title };
        return new DeckProfileContent
        {
            Name = "Varsayılan",
            Pages =
            [
                new DeckPage
                {
                    Id = "main", Title = "Ana",
                    Widgets =
                    [
                        W(DeckWidgetTypes.Media), W(DeckWidgetTypes.Volume),
                        W(DeckWidgetTypes.Clock), W(DeckWidgetTypes.Cpu), W(DeckWidgetTypes.Ram), W(DeckWidgetTypes.Gpu),
                        W(DeckWidgetTypes.Mic), A("win.desktop"), A("screen.snip"), A("win.explorer"),
                        A("app.browser"), A("win.taskView"), A("win.clipboard"), A("power.lock"),
                    ],
                },
                new DeckPage
                {
                    Id = "shortcuts", Title = "Kısayollar",
                    Widgets =
                    [
                        A("edit.copy"), A("edit.paste"), A("edit.cut"), A("edit.selectAll"), A("edit.undo"), A("edit.redo"), A("edit.save"), A("edit.find"),
                        A("win.snapLeft"), A("win.snapRight"), A("win.maximize"), A("win.nextMonitor"), A("win.switchApp"), A("win.desktopLeft"), A("win.desktopRight"), A("win.closeWindow"),
                        A("web.back"), A("web.forward"), A("web.refresh"), A("web.newTab"), A("web.closeTab"), A("web.reopenTab"), A("web.fullscreen"), A("win.search"),
                    ],
                },
                new DeckPage
                {
                    Id = "system", Title = "Sistem",
                    Widgets =
                    [
                        W(DeckWidgetTypes.Cpu), W(DeckWidgetTypes.Gpu), W(DeckWidgetTypes.Ram), W(DeckWidgetTypes.Disk),
                        W(DeckWidgetTypes.Network), W(DeckWidgetTypes.Storage), W(DeckWidgetTypes.Process), W(DeckWidgetTypes.Uptime),
                        W(DeckWidgetTypes.Battery), A("win.taskManager"), A("win.settings"),
                    ],
                },
                new DeckPage
                {
                    Id = "tools", Title = "Araçlar",
                    Widgets =
                    [
                        W(DeckWidgetTypes.Brightness), T(25, "Odaklan"), T(5, "Mola"), W(DeckWidgetTypes.Stopwatch),
                        A("app.calculator"), A("app.notepad"), A("app.terminal"), A("screen.shot"), A("screen.record"), A("screen.off"),
                        A("power.sleep"), A("power.restart"), A("power.shutdown"), A("power.cancel"),
                    ],
                },
            ],
        };
    }
}
