using System.Diagnostics;

namespace MyG.MobileMonitor.Services;

/// <summary>Kaldırma / güncelleme öncesi temizlik.</summary>
public static class Cleanup
{
    /// <summary>Bu uygulamanın engine klasöründen çalışan tüm motor süreçlerini kapatır (dosya kilidi kalmasın).</summary>
    public static void StopEngines()
    {
        var engineDir = Path.Combine(AppContext.BaseDirectory, "engine");
        foreach (var p in Process.GetProcessesByName("sunshine"))
        {
            try
            {
                var path = p.MainModule?.FileName ?? "";
                if (path.StartsWith(engineDir, StringComparison.OrdinalIgnoreCase)) p.Kill(entireProcessTree: true);
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    /// <summary>Bizim adb sunucumuzu kapatır (USB modu).</summary>
    public static void StopAdb()
    {
        if (!UsbLink.HasAdb) return;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(UsbLink.AdbExe, "kill-server")
            { UseShellExecute = false, CreateNoWindow = true })!;
            p.WaitForExit(5000);
        }
        catch { }
    }

    /// <summary>Program kaldırılırken: motor, açılış görevi ve güvenlik duvarı kuralı temizlenir.</summary>
    public static void BeforeUninstall()
    {
        StopEngines();
        StopAdb();
        try { Audio.SpeakerSilencer.CreateDefault().RestorePending(); } catch { }   // PC sessiz kalmasın
        try { AutoStart.Set(false); } catch { }
        foreach (var rule in new[] { EngineHost.FirewallRuleName, QrPairingServer.FirewallRuleName, Deck.DeckService.FirewallRuleName })
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("netsh.exe",
                    $"advfirewall firewall delete rule name=\"{rule}\"")
                { UseShellExecute = false, CreateNoWindow = true })!;
                p.WaitForExit(10000);
            }
            catch { }
        }
    }
}
