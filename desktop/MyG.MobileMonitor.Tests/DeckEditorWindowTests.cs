using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyG.MobileMonitor.Deck;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class DeckEditorWindowTests : IDisposable
{
    readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    static ResourceDictionary AppResources([CallerFilePath] string here = "")
    {
        var xaml = File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "MyG.MobileMonitor", "App.xaml"));
        const string open = "<Application.Resources>";
        int from = xaml.IndexOf(open, StringComparison.Ordinal) + open.Length, to = xaml.IndexOf("</Application.Resources>", StringComparison.Ordinal);
        return (ResourceDictionary)XamlReader.Parse(
            "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" + xaml[from..to] + "</ResourceDictionary>");
    }

    /// <summary>Düzenleyici hazır panelle açılır ve çizilir. MYG_SCREENSHOT_DIR verilirse PNG kaydedilir.</summary>
    [Fact]
    public void Editor_opens_with_default_panel()
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            // App sınıfı kurulmaz: WPF onu kurar kurmaz OnStartup'ı sıraya alır ve gerçek uygulama başlar. Yalnız renk/stiller okunur
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            try
            {
                app.Resources = AppResources();
                var shortcuts = new DeckShortcutStore(_dir.File("s.json"));
                shortcuts.Add(new DeckShortcut { Id = "win", Title = "Windows", Kind = DeckShortcutKind.Folder, Target = @"C:\Windows", Icon = DeckShortcutStore.ExtractIcon(@"C:\Windows") });
                Assert.NotNull(shortcuts.Get("win")!.Icon);
                var w = new DeckEditorWindow(null!, new DeckProfileStore(_dir.File("p.json")), shortcuts) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, ShowInTaskbar = false };
                w.Show();
                w.UpdateLayout();
                var root = (FrameworkElement)w.Content;
                Assert.True(root.ActualWidth > 800);
                if (Environment.GetEnvironmentVariable("MYG_SCREENSHOT_DIR") is { Length: > 0 } dir)
                {
                    var v = new DrawingVisual();
                    using (var dc = v.RenderOpen())
                    {
                        dc.DrawRectangle(w.Background, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
                        dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(16, 16, root.ActualWidth, root.ActualHeight));
                    }
                    var bmp = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(v);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    Directory.CreateDirectory(dir);
                    using var f = File.Create(Path.Combine(dir, "deck-duzenleyici.png"));
                    png.Save(f);
                }
                w.Close();
            }
            catch (Exception ex) { error = ex; }
            finally { app.Dispatcher.InvokeShutdown(); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        Assert.True(t.Join(TimeSpan.FromSeconds(60)), "Pencere 60 sn içinde açılıp kapanmadı.");
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
