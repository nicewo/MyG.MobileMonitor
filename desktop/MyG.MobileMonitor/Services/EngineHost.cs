using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace MyG.MobileMonitor.Services;

/// <summary>
/// Yayın motorunu (sunshine.exe) yönetir: kendi ayar dosyasını yazar, başlatır, durdurur.
/// Motorun tüm verisi %ProgramData%\MyGTech\MobileMonitor altında tutulur; kurulu bir Apollo'nun ayarlarına dokunulmaz.
/// </summary>
public sealed class EngineHost
{
    public const int BasePort = 47989;
    public const int WebPort = BasePort + 1; // 47990
    public const string FirewallRuleName = "MyGMobileMonitor";

    Process? _proc;

    public string? EngineExe { get; }
    public bool IsBundledEngine { get; }
    public bool IsRunning => _proc is { HasExited: false };

    static string ConfFile => Path.Combine(AppSettings.DataDir, "sunshine.conf");
    public static string LogFile => Path.Combine(AppSettings.DataDir, "sunshine.log");

    public EngineHost()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "engine", "sunshine.exe");
        if (File.Exists(bundled)) { EngineExe = bundled; IsBundledEngine = true; return; }

        // Geliştirme/deneme: kendi motorumuz yoksa kurulu Apollo motorunu kullan (ayarları ayrı tutulur)
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var dir in new[] { "MyGMobileMonitor", "Apollo" })
        {
            var p = Path.Combine(pf, dir, "sunshine.exe");
            if (File.Exists(p)) { EngineExe = p; return; }
        }
    }

    /// <summary>Motor ayar dosyasını ve tek uygulamalık apps.json'u yazar.</summary>
    /// <param name="captureDevice">Yalnız bu ses çıkışı yakalanır; boşsa Windows'un varsayılan çıkışı.</param>
    public void WriteConfig(bool usbMode, string captureDevice = "")
    {
        Directory.CreateDirectory(AppSettings.DataDir);
        Directory.CreateDirectory(Path.Combine(AppSettings.DataDir, "credentials"));
        string P(string name) => Path.Combine(AppSettings.DataDir, name).Replace('\\', '/');

        var conf = new StringBuilder()
            .AppendLine("# MyG MobileMonitor tarafından otomatik yazılır; elle değiştirmeyin.")
            .AppendLine($"sunshine_name = {Environment.MachineName}")
            .AppendLine("origin_web_ui_allowed = pc")
            // Motorun kendi tepsi simgesi kapalı: kullanıcı yalnız MyG MobileMonitor simgesini görür
            .AppendLine("system_tray = disabled")
            .AppendLine($"file_apps = {P("apps.json")}")
            .AppendLine($"file_state = {P("sunshine_state.json")}")
            .AppendLine($"credentials_file = {P("sunshine_state.json")}")
            .AppendLine($"log_path = {P("sunshine.log")}")
            .AppendLine($"pkey = {P("credentials/cakey.pem")}")
            .AppendLine($"cert = {P("credentials/cacert.pem")}")
            // Wi-Fi: paket kaybına dayanıklılık için yüksek FEC + tablet ekranına yetecek bit hızı tavanı.
            // USB kablo: kayıp yok, FEC düşük, bit hızı serbest (USB 2.0 tethering ~100+ Mbps).
            .AppendLine(usbMode ? "fec_percentage = 10" : "fec_percentage = 35")
            .AppendLine(usbMode ? "max_bitrate = 50000" : $"max_bitrate = {WifiMaxKbps}")
            // Varsayılan çıkışı yalnız PC uygulaması değiştirir (Audio/): motor sanal aygıta kendisi geçmez, sürücü kurmaz
            .AppendLine("virtual_sink = none")
            .AppendLine("install_steam_audio_drivers = disabled")
            .AppendLine(captureDevice.Length > 0 ? $"capture_sink = {captureDevice.ReplaceLineEndings("")}" : "")
            .ToString();
        File.WriteAllText(ConfFile, conf);

        // Sadece masaüstü paylaşımı: tek uygulama
        const string apps = """
        {
          "env": {},
          "apps": [
            {
              "name": "Masaüstü",
              "image-path": "desktop.png",
              "allow-client-commands": false
            }
          ]
        }
        """;
        File.WriteAllText(Path.Combine(AppSettings.DataDir, "apps.json"), apps);
    }

    /// <summary>Web API kullanıcı adı/şifresini motora kaydeder (ilk çalıştırma).</summary>
    public async Task SetCredentialsAsync(string user, string password)
    {
        if (EngineExe is null) throw new InvalidOperationException("Motor bulunamadı.");
        var psi = new ProcessStartInfo(EngineExe)
        {
            WorkingDirectory = Path.GetDirectoryName(EngineExe)!,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(ConfFile);
        psi.ArgumentList.Add("--creds");
        psi.ArgumentList.Add(user);
        psi.ArgumentList.Add(password);
        using var p = Process.Start(psi)!;
        await p.WaitForExitAsync();
    }

    public void Start()
    {
        if (IsRunning) return;
        if (EngineExe is null) throw new InvalidOperationException("Motor bulunamadı.");
        var psi = new ProcessStartInfo(EngineExe)
        {
            WorkingDirectory = Path.GetDirectoryName(EngineExe)!,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(ConfFile);
        // Önceki bir çökmeden kalmış motor varsa kapat (port ve dosya kilidi kalmasın)
        if (IsBundledEngine) Cleanup.StopEngines();
        _proc = Process.Start(psi);
        // Motoru uygulamaya bağla: uygulama hangi yolla kapanırsa kapansın (çökme, Görev Yöneticisi) motor da kapanır
        if (_proc is not null) KillOnCloseJob.Assign(_proc);
    }

    public async Task StopAsync(EngineApi? api)
    {
        if (!IsRunning) return;
        try { if (api is not null) await api.QuitAsync(); } catch { /* zaten kapanıyor olabilir */ }
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _proc!.WaitForExitAsync(cts.Token);
        }
        catch
        {
            try { _proc!.Kill(entireProcessTree: true); } catch { }
        }
        _proc = null;
    }

    /// <summary>Kapanışta senkron temizlik.</summary>
    public void KillNow()
    {
        try { if (IsRunning) _proc!.Kill(entireProcessTree: true); } catch { }
    }

    // ---- Ortam kontrolleri ----

    /// <summary>Motorun portu başka bir program (ör. çalışan Apollo) tarafından tutuluyor mu?</summary>
    public static bool IsPortBusy()
    {
        var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        return listeners.Any(e => e.Port == BasePort || e.Port == WebPort);
    }

    public static bool IsApolloServiceRunning()
    {
        var output = RunHidden("sc.exe", "query ApolloService");
        return output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
    }

    public static void StopApolloService()
    {
        RunHidden("sc.exe", "stop ApolloService");
        // Bir sonraki açılışta kendiliğinden başlamasın diye elle başlatmaya çek
        RunHidden("sc.exe", "config ApolloService start= demand");
        // Tepside açık kalan Apollo/sunshine süreçleri
        foreach (var p in Process.GetProcessesByName("sunshine"))
        {
            try
            {
                var path = p.MainModule?.FileName ?? "";
                if (path.Contains(@"\Apollo\", StringComparison.OrdinalIgnoreCase)) p.Kill(true);
            }
            catch { }
        }
    }

    /// <summary>SudoVDA sanal ekran sürücüsü kurulu mu?</summary>
    public static bool IsVirtualDisplayDriverInstalled()
    {
        var output = RunHidden("pnputil.exe", "/enum-devices /class Display");
        return output.Contains("SudoMaker", StringComparison.OrdinalIgnoreCase)
            || output.Contains("SudoVDA", StringComparison.OrdinalIgnoreCase);
    }

    public string? DriverInstallScript
    {
        get
        {
            if (EngineExe is null) return null;
            var p = Path.Combine(Path.GetDirectoryName(EngineExe)!, "drivers", "sudovda", "install.bat");
            return File.Exists(p) ? p : null;
        }
    }

    public static string DriverLogFile => Path.Combine(AppSettings.DataDir, "driver-install.log");

    /// <summary>SudoVDA'yı kurar; çıktı driver-install.log'a yazılır. Eksik dosya varsa hata mesajını döndürür.</summary>
    public async Task<string?> InstallDriverAsync()
    {
        var script = DriverInstallScript ?? throw new FileNotFoundException("Sürücü kurulum dosyası bulunamadı.");
        var dir = Path.GetDirectoryName(script)!;
        var missing = new[] { "SudoVDA.dll", "nefconc.exe", "SudoVDA.inf", "sudovda.cat", "sudovda.cer" }
            .Where(n => !File.Exists(Path.Combine(dir, n))).ToArray();
        Directory.CreateDirectory(AppSettings.DataDir);
        if (missing.Length > 0)
        {
            var msg = "Sürücü paketi eksik: " + string.Join(", ", missing) + ". Uygulamanın güncel sürümünü kurun.";
            await File.WriteAllTextAsync(DriverLogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}\r\n");
            return msg;
        }
        var psi = new ProcessStartInfo("cmd.exe", $"/c \"\"{script}\"\"")
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        await File.WriteAllTextAsync(DriverLogFile,
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} exit={p.ExitCode}\r\n{await stdout}\r\n{await stderr}");
        // Aygıtın sistemde belirmesi birkaç saniye sürebilir
        for (int i = 0; i < 10 && !IsVirtualDisplayDriverInstalled(); i++) await Task.Delay(1000);
        return null;
    }

    /// <summary>Motor exe'si için gelen bağlantı kuralını (yoksa) ekler.</summary>
    public void EnsureFirewallRule()
    {
        if (EngineExe is null) return;
        var show = RunHidden("netsh.exe", $"advfirewall firewall show rule name=\"{FirewallRuleName}\" verbose");
        if (show.Contains(EngineExe, StringComparison.OrdinalIgnoreCase)) return;
        RunHidden("netsh.exe", $"advfirewall firewall delete rule name=\"{FirewallRuleName}\"");
        RunHidden("netsh.exe", $"advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow program=\"{EngineExe}\" enable=yes profile=any");
    }

    /// <summary>Wi-Fi bit hızı tavanı. USB modunda motorun tavanı yüksektir; Wi-Fi'ye geçen tablete bu değer bildirilir.</summary>
    public const int WifiMaxKbps = 15000;

    /// <summary>Varsayılan ağ geçidine giden arayüzün IPv4 adresi.</summary>
    public static string? GetLocalIp()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var props = ni.GetIPProperties();
            if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork)) continue;
            var ip = props.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
            if (ip is not null) return ip.Address.ToString();
        }
        return null;
    }

    static string RunHidden(string file, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return output;
        }
        catch { return ""; }
    }
}
