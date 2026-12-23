using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Deck;

/// <summary>
/// Öndeki programı izler (yalnız süreç adı; pencere başlığı okunmaz). Kısa süreli geçişler (görev çubuğu, Alt+Tab)
/// bildirilmesin diye program arka arkaya iki okumada aynı olmalıdır.
/// </summary>
public sealed class ForegroundApp : IDisposable
{
    // Bunlar öne gelince kullanıcı program değiştirmiş sayılmaz
    static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
        { "Idle", "LockApp", "LogonUI", "SearchHost", "ShellExperienceHost", "StartMenuExperienceHost", "MyG.MobileMonitor" };

    readonly Func<string?> _read;
    readonly Timer? _timer;
    string? _candidate;

    public string? Current { get; private set; }
    public event Action<string>? Changed;

    public ForegroundApp(Func<string?>? read = null, bool poll = true)
    {
        _read = read ?? Read;
        if (poll) _timer = new Timer(_ => Tick(), null, 500, 500);
    }

    public void Tick()
    {
        var p = _read();
        if (p is null || Ignored.Contains(p)) return;
        bool stable = p == _candidate;
        _candidate = p;
        if (!stable || p == Current) return;
        Current = p;
        Changed?.Invoke(p);
    }

    static string? Read()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out uint pid) == 0) return null;
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
    }

    public void Dispose() => _timer?.Dispose();

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
