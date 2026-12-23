using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MyG.MobileMonitor.Deck.Commands;

public sealed record ClipItem(long Id, string Text);

public interface IClipboardHistory
{
    /// <summary>Yeniden eskiye son kopyalanan metinler.</summary>
    IReadOnlyList<ClipItem> Items { get; }
    event Action? Changed;
    void EnsureStarted();
    /// <summary>Metni panoya koyar ve öndeki pencereye yapıştırır.</summary>
    void Paste(long id);
}

/// <summary>
/// PC'de son kopyalanan metinler. Yalnız bellekte tutulur; diske ve günlüğe yazılmaz, program kapanınca silinir.
/// Parola yöneticilerinin "geçmişe alma" diye işaretlediği içerik alınmaz. Pano Windows'ta STA iş parçacığı ister;
/// bu yüzden kendi iş parçacığı ve ileti penceresi vardır.
/// </summary>
public sealed class ClipboardHistory : IClipboardHistory, IDisposable
{
    public const int MaxItems = 12, MaxChars = 100_000;
    const int WM_CLIPBOARDUPDATE = 0x031D;

    readonly object _gate = new();
    readonly List<ClipItem> _items = new();
    long _nextId;
    Dispatcher? _dispatcher;
    bool _disposed;

    public event Action? Changed;
    public IReadOnlyList<ClipItem> Items { get { lock (_gate) return _items.ToList(); } }

    public void EnsureStarted()
    {
        lock (_gate)
        {
            if (_dispatcher is not null || _disposed) return;
            using var ready = new ManualResetEventSlim();
            var t = new Thread(() =>
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                using var src = new HwndSource(new HwndSourceParameters("MyG Pano") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
                src.AddHook(Hook);
                AddClipboardFormatListener(src.Handle);
                _dispatcher.BeginInvoke(Read);
                ready.Set();
                Dispatcher.Run();
                RemoveClipboardFormatListener(src.Handle);
            }) { IsBackground = true, Name = "Pano" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.Wait();
        }
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE) Read();
        return IntPtr.Zero;
    }

    void Read()
    {
        // Kopyalayan program panoyu hâlâ açık tutuyor olabilir
        for (int i = 0; i < 6; i++)
        {
            try
            {
                var d = Clipboard.GetDataObject();
                if (d is null || IsPrivate(d) || d.GetData(DataFormats.UnicodeText) is not string text) return;
                Add(text);
                return;
            }
            catch (Exception ex) when (ex is COMException or OutOfMemoryException) { Thread.Sleep(40); }
        }
    }

    static bool IsPrivate(IDataObject d) =>
        d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || d.GetDataPresent("Clipboard Viewer Ignore")
        || d.GetDataPresent("CanIncludeInClipboardHistory") && d.GetData("CanIncludeInClipboardHistory") is MemoryStream { Length: >= 4 } ms && ms.ReadByte() == 0;

    /// <summary>Aynı metin yeniden kopyalanırsa başa taşınır; boş ve aşırı uzun metin alınmaz.</summary>
    public void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxChars) return;
        lock (_gate)
        {
            if (_items.Count > 0 && _items[0].Text == text) return;
            _items.RemoveAll(x => x.Text == text);
            _items.Insert(0, new ClipItem(++_nextId, text));
            if (_items.Count > MaxItems) _items.RemoveRange(MaxItems, _items.Count - MaxItems);
        }
        Changed?.Invoke();
    }

    public void Paste(long id)
    {
        var item = Items.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("Bu kayıt artık panoda yok.");
        if (_dispatcher is not { } d) throw new InvalidOperationException("Pano hazır değil.");
        d.Invoke(() =>
        {
            for (int i = 0; ; i++)
                try { Clipboard.SetDataObject(item.Text, copy: true); break; }
                catch (COMException) when (i < 6) { Thread.Sleep(40); }
        });
        KeyCombo.TryParse("Ctrl+V", out var paste);
        paste.Send();
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; _items.Clear(); }
        _dispatcher?.InvokeShutdown();
    }

    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
