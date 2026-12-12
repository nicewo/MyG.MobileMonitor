using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MyG.MobileMonitor.Services;

/// <summary>
/// Telefonun QR ile açtığı küçük yerel web sunucusu (sadece aynı ağ, internet gerekmez).
///  /?t=...        → karşılama: uygulama kuruluysa intent:// ile doğrudan açılıp eşleşir; kurulu değilse /kur'a düşer
///  /link?t=...    → her çağrıda taze OTP'li eşleştirme bağlantısı (kurulum 3 dakikayı aşsa da sorun olmaz)
///  /kur?t=...     → "Uygulama yok, kuralım mı?" sayfası
///  /MyG.MobileMonitor.apk → PC kurulumunun içindeki APK
///  /surum         → paketteki APK sürümü (tablet uygulaması kendini güncellemek için sorar)
/// QR oturumu (t) yalnızca QR penceresi açıkken ve en fazla 10 dakika geçerlidir; ağdaki başka biri eşleşme alamaz.
/// </summary>
public sealed class QrPairingServer : IDisposable
{
    public const int Port = 47995;
    public const string FirewallRuleName = "MyGMobileMonitor-QR";
    public const string AndroidPackage = "com.myg.mobilemonitor";

    readonly Func<Task<(string otp, string passphrase)>> _requestOtp;
    HttpListener? _listener;
    string? _token;
    DateTime _tokenExpiresUtc;

    public QrPairingServer(Func<Task<(string otp, string passphrase)>> requestOtp) => _requestOtp = requestOtp;

    public static string ApkPath => Path.Combine(AppContext.BaseDirectory, "apk", "MyG.MobileMonitor.apk");
    public static bool HasApk => File.Exists(ApkPath);

    static readonly Lazy<(int code, string name)?> _apkVersion = new(() =>
    {
        try
        {
            var f = Path.Combine(AppContext.BaseDirectory, "apk", "version.json");
            if (!HasApk || !File.Exists(f)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(f));
            var r = doc.RootElement;
            return (r.GetProperty("versionCode").GetInt32(), r.GetProperty("versionName").GetString() ?? "");
        }
        catch { return null; }
    });

    /// <summary>Paketteki APK'nın sürümü (CI'ın yazdığı apk\version.json). Yoksa null.</summary>
    public static (int code, string name)? ApkVersion => _apkVersion.Value;
    public bool IsRunning => _listener?.IsListening == true;

    public void Start()
    {
        if (IsRunning) return;
        EnsureFirewallRule();
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://+:{Port}/");   // yönetici olarak çalıştığımız için URL ACL gerekmez
        _listener.Start();
        _ = Task.Run(LoopAsync);
    }

    public void Stop()
    {
        EndSession();
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        _listener = null;
    }

    /// <summary>Yeni QR oturumu açar, telefonun okutacağı adresi döndürür.</summary>
    public string? NewSession(string ip)
    {
        if (!IsRunning) return null;
        _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        _tokenExpiresUtc = DateTime.UtcNow.AddMinutes(10);
        return $"http://{ip}:{Port}/?t={_token}";
    }

    public void EndSession() => _token = null;

    bool TokenOk(HttpListenerRequest req) =>
        _token is not null && DateTime.UtcNow < _tokenExpiresUtc &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(req.QueryString["t"] ?? ""), Encoding.ASCII.GetBytes(_token));

    async Task LoopAsync()
    {
        while (_listener is { IsListening: true } l)
        {
            HttpListenerContext ctx;
            try { ctx = await l.GetContextAsync(); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    async Task HandleAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        try
        {
            var path = req.Url?.AbsolutePath.TrimEnd('/') ?? "";
            switch (path)
            {
                case "" when TokenOk(req):
                    await WriteHtml(res, LandingPage(req.QueryString["t"]!));
                    break;
                case "/kur" when TokenOk(req):
                    await WriteHtml(res, InstallPage(req.QueryString["t"]!));
                    break;
                case "/link" when TokenOk(req):
                    var (otp, passphrase) = await _requestOtp();
                    var host = req.Url!.Host;                       // telefonun bize ulaştığı IP
                    var name = Uri.EscapeDataString(Environment.MachineName);
                    var fallback = Uri.EscapeDataString($"http://{host}:{Port}/kur?t={req.QueryString["t"]}");
                    var intent = $"intent://{host}:{EngineHost.BasePort}?pin={otp}&passphrase={passphrase}&name={name}" +
                                 $"#Intent;scheme=mygmm;package={AndroidPackage};S.browser_fallback_url={fallback};end";
                    await WriteJson(res, new { intent });
                    break;
                case "/surum" when ApkVersion is { } v:
                    // Tablet uygulaması bağlanınca sorar; kendi sürümü eskiyse APK'yı buradan indirip güncellemeyi önerir.
                    // Token gerekmez: sürüm bilgisi gizli değil, APK zaten açık ve Android yalnızca aynı imzalı APK'yı güncelleme olarak kabul eder.
                    await WriteJson(res, new { versionCode = v.code, versionName = v.name });
                    break;
                case "/MyG.MobileMonitor.apk" when HasApk:
                    res.ContentType = "application/vnd.android.package-archive";
                    res.AddHeader("Content-Disposition", "attachment; filename=\"MyG.MobileMonitor.apk\"");
                    await using (var fs = File.OpenRead(ApkPath))
                    {
                        res.ContentLength64 = fs.Length;
                        await fs.CopyToAsync(res.OutputStream);
                    }
                    break;
                default:
                    res.StatusCode = 404;
                    await WriteHtml(res, Page("Bağlantının süresi doldu",
                        "<p>Bu QR artık geçerli değil. PC'deki MyG MobileMonitor'da <b>QR ile ekle</b>'ye basıp yeni QR'ı okutun.</p>"));
                    break;
            }
        }
        catch (Exception ex)
        {
            try
            {
                res.StatusCode = 500;
                await WriteHtml(res, Page("Hata", $"<p>{WebUtility.HtmlEncode(ex.Message)}</p>"));
            }
            catch { }
        }
        finally
        {
            try { res.Close(); } catch { }
        }
    }

    static async Task WriteHtml(HttpListenerResponse res, string html)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        res.ContentType = "text/html; charset=utf-8";
        res.AddHeader("Cache-Control", "no-store");
        res.ContentLength64 = bytes.Length;
        await res.OutputStream.WriteAsync(bytes);
    }

    static async Task WriteJson(HttpListenerResponse res, object obj)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(obj);
        res.ContentType = "application/json";
        res.AddHeader("Cache-Control", "no-store");
        res.ContentLength64 = bytes.Length;
        await res.OutputStream.WriteAsync(bytes);
    }

    // ---- Sayfalar (MYG paleti, telefona göre) ----

    static string Page(string title, string body, string script = "") => $$"""
        <!DOCTYPE html>
        <html lang="tr"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width,initial-scale=1">
        <title>MyG MobileMonitor</title>
        <style>
          body{margin:0;background:#15181C;color:#E8ECF1;font-family:system-ui,-apple-system,"Segoe UI",Roboto,sans-serif}
          main{max-width:460px;margin:0 auto;padding:28px 20px}
          h1{font-size:22px;margin:0 0 6px} .sub{color:#8B96A3;margin:0 0 22px}
          .brand{color:#2E9BFF;font-weight:700;letter-spacing:.5px;font-size:13px;margin-bottom:18px}
          .btn{display:block;text-align:center;padding:15px;border-radius:12px;background:#2E9BFF;color:#fff;
               font-weight:600;font-size:17px;text-decoration:none;margin:12px 0;border:0;width:100%;box-sizing:border-box}
          .btn.alt{background:#2C333C} .btn.orange{background:#FF8A1F}
          .card{background:#1F242B;border:1px solid #2C333C;border-radius:12px;padding:14px 16px;margin:14px 0}
          ol{padding-left:20px;margin:6px 0} li{margin:6px 0;color:#C9D1DA} small{color:#8B96A3}
        </style></head>
        <body><main>
        <div class="brand">⚡ MYG TECH</div>
        <h1>{{title}}</h1>
        {{body}}
        </main>
        <script>{{script}}</script>
        </body></html>
        """;

    static string LandingPage(string t) => Page(
        "Bu PC'ye bağlan",
        $"""
        <p class="sub">{WebUtility.HtmlEncode(Environment.MachineName)} — telefonun ek monitör olarak eşleşecek.</p>
        <a id="open" class="btn" href="#">Uygulamada aç ve eşleştir</a>
        <a class="btn alt" href="/kur?t={t}">Uygulama yüklü değil, kur</a>
        <div class="card"><small>Uygulama yüklüyse otomatik açılır. Açılmazsa yukarıdaki butona dokun.
        Yüklü değilse kurulum sayfasına yönlendirilirsin.</small></div>
        """,
        $$"""
        async function go(auto){
          try{
            const r = await fetch('/link?t={{t}}', {cache:'no-store'});
            if(!r.ok){ location.reload(); return; }
            const j = await r.json();
            document.getElementById('open').href = j.intent;
            if(auto) location.href = j.intent;
          }catch(e){}
        }
        document.getElementById('open').addEventListener('click', async e => { e.preventDefault(); await go(true); });
        go(true);
        """);

    string InstallPage(string t) => Page(
        "Uygulama yok, kuralım mı?",
        (HasApk
            ? """
              <p class="sub">MyG MobileMonitor bu telefonda kurulu değil. Dosya doğrudan PC'den iner, internet gerekmez.</p>
              <a class="btn orange" href="/MyG.MobileMonitor.apk">Uygulamayı indir ve kur</a>
              """
            : $"""
              <p class="sub">Bu PC'deki sürümde kurulum dosyası yok. GitHub'dan indirebilirsin.</p>
              <a class="btn orange" href="{UpdateService.RepositoryUrl}/releases/latest">GitHub'dan indir</a>
              """) +
        $"""
        <div class="card"><ol>
          <li>İnen <b>MyG.MobileMonitor.apk</b> dosyasına dokun.</li>
          <li>"Bu kaynaktan uygulama yüklemeye izin ver" sorulursa izin ver, geri dön.</li>
          <li><b>Yükle</b>'ye dokun.</li>
          <li>Kurulum bitince bu sayfaya dönüp aşağıdaki butona bas.</li>
        </ol></div>
        <a id="pair" class="btn" href="#">Kurulumu bitirdim, eşleştir</a>
        """,
        $$"""
        document.getElementById('pair').addEventListener('click', async e => {
          e.preventDefault();
          const r = await fetch('/link?t={{t}}', {cache:'no-store'});
          if(!r.ok){ alert('QR süresi doldu. PC\'de yeni QR açın.'); return; }
          location.href = (await r.json()).intent;
        });
        """);

    static void EnsureFirewallRule()
    {
        // HttpListener http.sys (System) üzerinden dinler: program kuralı işlemez, port kuralı gerekir
        var show = Run("netsh.exe", $"advfirewall firewall show rule name=\"{FirewallRuleName}\"");
        if (show.Contains(FirewallRuleName, StringComparison.OrdinalIgnoreCase) && show.Contains(Port.ToString())) return;
        Run("netsh.exe", $"advfirewall firewall delete rule name=\"{FirewallRuleName}\"");
        Run("netsh.exe", $"advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow protocol=TCP localport={Port} profile=any");
    }

    static string Run(string file, string args)
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            return o;
        }
        catch { return ""; }
    }

    public void Dispose() => Stop();
}
