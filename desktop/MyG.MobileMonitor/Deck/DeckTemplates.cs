namespace MyG.MobileMonitor.Deck;

/// <summary>Hazır paneller. Yeni kurulumda ve hiç düzenlenmemiş boş profilde <see cref="Default"/> kullanılır.</summary>
public static class DeckTemplates
{
    /// <summary>Önceki sürümlerin hazır panelleri. Kayıtlı profil bunlardan biriyle birebir aynıysa kullanıcı düzenlememiştir ve yenisiyle değişir.</summary>
    public static readonly IReadOnlyList<Func<DeckProfileContent>> Previous = [V1, V2, V3, V4];

    /// <summary>V4 + ses sayfası; uygulama sesleri Araçlar'dan oraya taşındı.</summary>
    public static DeckProfileContent Default()
    {
        var c = V4();
        c.Pages.First(p => p.Id == "tools").Widgets.RemoveAll(w => w.Type == DeckWidgetTypes.Mixer);
        c.Pages.Insert(2, new DeckPage
        {
            Id = "audio", Title = "Ses",
            Widgets =
            [
                // 8 sütunda iki satır: üstte ana ses ve medya, altında iki liste yan yana. Telefonda alt alta dizilir
                new() { Id = "a1", Type = DeckWidgetTypes.Volume }, new() { Id = "a2", Type = DeckWidgetTypes.Media },
                new() { Id = "a3", Type = DeckWidgetTypes.Outputs }, new() { Id = "a4", Type = DeckWidgetTypes.Mixer, Span = 4 },
            ],
        });
        return c;
    }

    /// <summary>V2 + uygulama sesleri + programa göre açılan sayfalar. PLC'ye yükleme ve çalıştır/durdur bilerek yoktur.</summary>
    public static DeckProfileContent V4() => WithApps("NewISPSoft", "ISPSoft");   // ISPSoft 3.x'in süreci NewISPSoft.exe

    /// <summary>1.0.68: ISPSoft sayfası yanlış süreç adına bağlıydı.</summary>
    public static DeckProfileContent V3() => WithApps("ISPSoft");

    static DeckProfileContent WithApps(params string[] ispSoft)
    {
        var c = V2();
        c.Pages[^1].Widgets.Insert(0, new() { Id = "x1", Type = DeckWidgetTypes.Mixer });
        void App(string id, string title, string[] apps, bool media, params string[] actions)
        {
            int n = 0;
            var w = new List<DeckWidget>();
            if (media) w.AddRange([new() { Id = $"{id}-{++n}", Type = DeckWidgetTypes.Media }, new() { Id = $"{id}-{++n}", Type = DeckWidgetTypes.Volume }]);
            w.AddRange(actions.Select(a => new DeckWidget { Id = $"{id}-{++n}", Type = DeckWidgetTypes.Action, Action = a }));
            c.Pages.Add(new DeckPage { Id = id, Title = title, Apps = [.. apps], Widgets = w });
        }
        App("app-web", "Tarayıcı", ["chrome", "msedge", "firefox", "brave", "opera"], true,
            "web.back", "web.forward", "web.refresh", "web.address", "web.newTab", "web.closeTab", "web.reopenTab", "edit.find",
            "web.prevTab", "web.nextTab", "web.fullscreen", "web.downloads", "web.bookmark", "web.zoomReset", "web.devTools", "edit.print");
        App("app-vs", "Visual Studio", ["devenv"], false,
            "dev.run", "dev.runNoDebug", "dev.stop", "dev.build", "dev.breakpoint", "dev.stepOver", "dev.stepInto", "dev.stepOut",
            "dev.definition", "dev.searchAll", "vs.goToAll", "vs.format", "dev.comment", "dev.uncomment", "edit.save", "edit.undo");
        App("app-code", "VS Code", ["Code"], false,
            "code.palette", "code.quickOpen", "dev.searchAll", "code.explorer", "code.git", "code.sidebar", "dev.definition", "code.format",
            "dev.run", "dev.stop", "dev.breakpoint", "dev.stepOver", "dev.comment", "dev.uncomment", "edit.save", "edit.undo");
        App("app-isp", "ISPSoft", ispSoft, false,
            "isp.online", "isp.networkBefore", "isp.networkAfter", "isp.instruction", "isp.comments", "isp.bookmark", "isp.prevBookmark", "isp.nextBookmark",
            "edit.save", "edit.undo", "edit.copy", "edit.paste");
        App("app-tia", "TIA Portal", ["Siemens.Automation.Portal"], false,
            "tia.compile", "tia.online", "tia.offline", "tia.monitor", "edit.save", "edit.undo", "edit.redo", "edit.find",
            "edit.copy", "edit.paste", "edit.cut", "edit.selectAll");
        App("app-sw", "SOLIDWORKS", ["SLDWORKS"], false,
            "sw.zoomFit", "sw.iso", "sw.normal", "sw.front", "sw.top", "sw.right", "sw.rebuild", "sw.forceRebuild",
            "sw.shortcutBar", "edit.undo", "edit.save", "edit.copy");
        App("app-xl", "Excel", ["EXCEL"], false,
            "xl.edit", "xl.format", "xl.filter", "xl.recalc", "xl.repeat", "xl.prevSheet", "xl.nextSheet", "xl.newSheet",
            "edit.copy", "edit.paste", "edit.undo", "edit.save");
        return c;
    }

    public static DeckProfileContent V2()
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
