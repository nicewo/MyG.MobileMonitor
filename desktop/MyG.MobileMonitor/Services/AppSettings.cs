using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MyG.MobileMonitor.Services;

/// <summary>Uygulama dosya yolları ve kalıcı ayarlar.</summary>
public sealed class AppSettings
{
    /// <summary>%ProgramData%\MyGTech\MobileMonitor — motor ayarları, eşleşen cihazlar, log.</summary>
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyGTech", "MobileMonitor");

    static string SettingsFile => Path.Combine(DataDir, "app.json");

    public string ApiUser { get; set; } = "myg";
    public string ApiPasswordProtected { get; set; } = "";
    public bool StartSharingOnLaunch { get; set; } = true;

    /// <summary>"wifi" ya da "usb".</summary>
    public string ConnectionMode { get; set; } = "wifi";
    public bool IsUsbMode => ConnectionMode == "usb";

    /// <summary>
    /// USB modunda telefonu USB hata ayıklama (adb) ile otomatik kur: uygulama kurulumu/güncelleme, USB tethering'i açma,
    /// eşleştirme. adb telefonda geniş yetki verir; bu yüzden varsayılan KAPALI. Kapalıyken PC adb'ye hiç dokunmaz,
    /// kullanıcı telefonda USB tethering'i kendisi açar ve uygulamadan bu PC'yi seçer.
    /// </summary>
    public bool UsbDebugSetup { get; set; }

    /// <summary>
    /// USB aksesuar (AOA) bağlantısı: hata ayıklama ve tethering olmadan kablo. UsbDk sürücüsü gerekir; açılırken
    /// kurulu değilse kullanıcıya sorulup kurulur. Deneysel (Faz 8), varsayılan kapalı.
    /// </summary>
    public bool UsbAccessory { get; set; }

    /// <summary>Eski sürüm kaydı; artık güven kaynağı değil (bkz. DeviceProfile.UsbSerial). Dosya uyumluluğu için duruyor.</summary>
    public List<string> UsbPairedSerials { get; set; } = new();

    /// <summary>USB ile takılı telefonun şarj gücünü masaüstünde (saatin üstünde) göster. adb kullanır; varsayılan kapalı.</summary>
    public bool ShowChargeOverlay { get; set; }

    /// <summary>
    /// Ayar dosyasını okur. Geçiş: <see cref="UsbDebugSetup"/> alanı olmayan (eski sürüm) dosyada USB modu
    /// kullanılıyorsa adb ile kurulum açık kabul edilir; mevcut USB tabletleri güncellemeden sonra da bağlanır.
    /// </summary>
    public static AppSettings FromJson(string json)
    {
        var s = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        if (System.Text.Json.Nodes.JsonNode.Parse(json) is System.Text.Json.Nodes.JsonObject o && !o.ContainsKey(nameof(UsbDebugSetup)) && s.IsUsbMode)
            s.UsbDebugSetup = true;
        return s;
    }

    public static AppSettings Load()
    {
        Directory.CreateDirectory(DataDir);
        try
        {
            if (File.Exists(SettingsFile))
                return FromJson(File.ReadAllText(SettingsFile));
        }
        catch { /* bozuk dosya: varsayılanla devam */ }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public string? GetApiPassword()
    {
        if (string.IsNullOrEmpty(ApiPasswordProtected)) return null;
        try { return Dpapi.Unprotect(ApiPasswordProtected); } catch { return null; }
    }

    public string CreateApiPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        var pw = RandomNumberGenerator.GetString(chars, 24);
        ApiPasswordProtected = Dpapi.Protect(pw);
        return pw;
    }
}

/// <summary>Windows DPAPI (makine kapsamı) — NuGet paketi gerektirmez.</summary>
static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)]
    struct DATA_BLOB { public int cbData; public IntPtr pbData; }

    const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;
    const int CRYPTPROTECT_LOCAL_MACHINE = 0x4;

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string? szDataDescr, IntPtr pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr hMem);

    public static string Protect(string plain) =>
        Convert.ToBase64String(Run(Encoding.UTF8.GetBytes(plain), protect: true));

    public static string Unprotect(string b64) =>
        Encoding.UTF8.GetString(Run(Convert.FromBase64String(b64), protect: false));

    static byte[] Run(byte[] input, bool protect)
    {
        var inBlob = new DATA_BLOB { cbData = input.Length, pbData = Marshal.AllocHGlobal(input.Length) };
        var outBlob = new DATA_BLOB();
        try
        {
            Marshal.Copy(input, 0, inBlob.pbData, input.Length);
            int flags = CRYPTPROTECT_UI_FORBIDDEN | CRYPTPROTECT_LOCAL_MACHINE;
            bool ok = protect
                ? CryptProtectData(ref inBlob, "MyG MobileMonitor", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, flags, ref outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, flags, ref outBlob);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }
}
