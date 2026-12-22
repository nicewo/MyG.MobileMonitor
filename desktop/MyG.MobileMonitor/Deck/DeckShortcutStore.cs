using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using MyG.MobileMonitor.Deck.Commands;
using MyG.MobileMonitor.Services;

namespace MyG.MobileMonitor.Deck;

public enum DeckShortcutKind { App, Folder, Url, Keys }

/// <summary>PC'de tanımlanan kısayol. Tablet yalnız kimliğini ve görünümünü bilir; hedefi görmez, değiştiremez.</summary>
public sealed record DeckShortcut
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required DeckShortcutKind Kind { get; init; }
    public required string Target { get; init; }
    /// <summary>Uygulamanın/klasörün kendi simgesi (PNG, base64). Yoksa genel simge çizilir.</summary>
    public string? Icon { get; init; }
}

/// <summary>Kısayol deposu (<c>deck-shortcuts.json</c>). Yalnız PC arayüzünden yazılır.</summary>
public sealed class DeckShortcutStore
{
    /// <summary>Widget'ta kısayol eylemi: <c>shortcut:&lt;kimlik&gt;</c>.</summary>
    public const string ActionPrefix = "shortcut:";
    public const int MaxShortcuts = 64, MaxIconChars = 40_000;

    public static string DefaultPath => Path.Combine(AppSettings.DataDir, "deck-shortcuts.json");

    readonly string _path;
    readonly object _gate = new();
    readonly List<DeckShortcut> _items = new();

    public DeckShortcutStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<List<DeckShortcut>>(File.ReadAllText(path), DeckProfileStore.JsonOptions) is { } list)
                _items.AddRange(list.Where(s => s is not null && Validate(s) is null).Take(MaxShortcuts));
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            try { File.Copy(path, path + ".bad", overwrite: true); } catch (IOException) { }
        }
    }

    public IReadOnlyList<DeckShortcut> GetAll() { lock (_gate) return _items.ToList(); }
    public DeckShortcut? Get(string id) { lock (_gate) return _items.FirstOrDefault(s => s.Id == id); }

    public void Add(DeckShortcut s)
    {
        if (Validate(s) is { } error) throw new ArgumentException(error);
        lock (_gate)
        {
            if (_items.Count >= MaxShortcuts) throw new InvalidOperationException($"En çok {MaxShortcuts} kısayol olabilir.");
            _items.Add(s);
            try { Save(); } catch { _items.Remove(s); throw; }
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            int i = _items.FindIndex(s => s.Id == id);
            if (i < 0) return;
            var old = _items[i];
            _items.RemoveAt(i);
            try { Save(); } catch { _items.Insert(i, old); throw; }
        }
    }

    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_items, DeckProfileStore.JsonOptions));
        File.Move(tmp, _path, overwrite: true);
    }

    /// <returns>Hata metni ya da null.</returns>
    public static string? Validate(DeckShortcut s)
    {
        if (!DeckProfileValidator.IsValidId(s.Id)) return "Geçersiz kısayol kimliği.";
        if (string.IsNullOrWhiteSpace(s.Title) || s.Title.Length > DeckProfileValidator.MaxTitle) return $"Ad 1-{DeckProfileValidator.MaxTitle} karakter olmalı.";
        if (string.IsNullOrWhiteSpace(s.Target) || s.Target.Length > 1024 || s.Target.Contains('"')) return "Hedef boş ya da geçersiz.";
        if (s.Icon is { Length: > MaxIconChars }) return "Simge çok büyük.";
        return s.Kind switch
        {
            DeckShortcutKind.Url => Uri.TryCreate(s.Target, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? null : "Adres http:// ya da https:// ile başlamalı.",
            DeckShortcutKind.Keys => KeyCombo.TryParse(s.Target, out _) ? null : "Tuşlar anlaşılamadı. Örnek: Ctrl+Shift+M",
            _ => Path.IsPathFullyQualified(s.Target) ? null : "Tam dosya yolu gerekli.",
        };
    }

    /// <summary>Dosyanın ya da klasörün Windows kabuğundaki simgesi (PNG, base64). Alınamazsa null.</summary>
    public static string? ExtractIcon(string path)
    {
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0) return null;
            if (factory.GetImage(new Size32 { W = 96, H = 96 }, 0x4 /* yalnız simge */, out var hbm) != 0) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(src));
                using var ms = new MemoryStream();
                png.Save(ms);
                var s = Convert.ToBase64String(ms.ToArray());
                return s.Length <= MaxIconChars ? s : null;
            }
            finally { DeleteObject(hbm); }
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException or NotSupportedException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)] struct Size32 { public int W, H; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(Size32 size, int flags, out IntPtr hbitmap); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid iid, out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
}
