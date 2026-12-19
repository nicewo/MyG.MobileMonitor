using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace MyG.MobileMonitor.Services;

public enum DriverInstallResult { Installed, InstalledRebootRequired, AlreadyInstalled, Cancelled, Failed }

/// <summary>
/// USB aksesuar (AOA) bağlantısı için gereken UsbDk sürücüsü (Daynix, Apache-2.0). UsbDk Android cihazı MTP sürücüsünü
/// kaldırmadan geçici olarak ele geçirir; çıkarınca eski sürücü döner. Kurulum yalnız kullanıcı onayıyla yapılır:
/// resmî GitHub sürümü indirilir, SHA-256 doğrulanır, msiexec yönetici izniyle sessiz çalıştırılır.
/// </summary>
public static class UsbDkInstaller
{
    public const string Version = "1.0.22";
    public const string Url = "https://github.com/daynix/UsbDk/releases/download/v1.00-22/UsbDk_1.0.22_x64.msi";
    public const string Sha256 = "91f6f695e1e13c656024e6d3b55620bf08d8835ef05ee0496935ba6bb62466a5";
    public const long SizeBytes = 6_348_800;

    const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\UsbDk";

    /// <summary>Sürücü servisi kayıtlı ve yardımcı kütüphane yerinde mi.</summary>
    public static bool IsInstalled()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ServiceKey);
        return key is not null && File.Exists(HelperDllPath);
    }

    public static string HelperDllPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "UsbDk Runtime Library", "UsbDkHelper.dll");

    public static bool HashMatches(byte[] data) =>
        Convert.ToHexStringLower(SHA256.HashData(data)) == Sha256;

    /// <summary>msiexec çıkış kodunu sonuca çevirir (0 başarı, 3010 yeniden başlatma, 1602/1223 kullanıcı iptali).</summary>
    public static DriverInstallResult MapExitCode(int code) => code switch
    {
        0 => DriverInstallResult.Installed,
        3010 or 1641 => DriverInstallResult.InstalledRebootRequired,
        1602 or 1223 => DriverInstallResult.Cancelled,
        _ => DriverInstallResult.Failed,
    };

    public static async Task<(DriverInstallResult Result, string? Error)> InstallAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (IsInstalled()) return (DriverInstallResult.AlreadyInstalled, null);
        if (!Environment.Is64BitOperatingSystem) return (DriverInstallResult.Failed, "Yalnız 64 bit Windows destekleniyor.");

        var dir = Path.Combine(AppSettings.DataDir, "drivers");
        Directory.CreateDirectory(dir);
        var msi = Path.Combine(dir, $"UsbDk_{Version}_x64.msi");
        try
        {
            byte[] data;
            if (File.Exists(msi) && HashMatches(data = await File.ReadAllBytesAsync(msi, ct))) { }
            else
            {
                progress?.Report("UsbDk indiriliyor…");
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
                data = await http.GetByteArrayAsync(Url, ct);
                if (!HashMatches(data)) return (DriverInstallResult.Failed, "İndirilen sürücü doğrulanamadı (SHA-256 uyuşmuyor). Kurulum yapılmadı.");
                await File.WriteAllBytesAsync(msi, data, ct);
            }

            progress?.Report("UsbDk kuruluyor (yönetici izni)…");
            var log = Path.Combine(dir, "usbdk-install.log");
            using var p = Process.Start(new ProcessStartInfo("msiexec.exe", $"/i \"{msi}\" /qn /norestart /l*v \"{log}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
            })!;
            await p.WaitForExitAsync(ct);
            var r = MapExitCode(p.ExitCode);
            return r == DriverInstallResult.Failed ? (r, $"msiexec hata kodu {p.ExitCode}. Ayrıntı: {log}") : (r, null);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return (DriverInstallResult.Cancelled, null); }   // UAC reddedildi
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        { return (DriverInstallResult.Failed, ex.Message); }
    }
}
