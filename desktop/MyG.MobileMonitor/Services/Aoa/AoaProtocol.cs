using System.Text;

namespace MyG.MobileMonitor.Services.Aoa;

/// <summary>USB kontrol aktarımı (endpoint 0). Gerçek uygulaması UsbDk; testlerde sahte.</summary>
public interface IUsbControl
{
    /// <summary>Cihazdan veri okur; okunan bayt sayısını döner.</summary>
    int ControlIn(byte requestType, byte request, ushort value, ushort index, Span<byte> data);
    void ControlOut(byte requestType, byte request, ushort value, ushort index, ReadOnlySpan<byte> data);
}

/// <summary>Telefona gönderilen aksesuar kimliği. Android tarafındaki accessory_filter.xml ile birebir eşleşmeli.</summary>
public sealed record AccessoryIdentity(string Manufacturer, string Model, string Description, string Version, string Uri, string Serial)
{
    public static AccessoryIdentity ForThisPc(string version) => new(
        "MYG TECH", "MyG MobileMonitor", "MyG MobileMonitor USB baglantisi", version,
        "https://myusufgultekin.web.app", MachineSerial());

    /// <summary>Makine adını açık etmeyen sabit seri: adın SHA-256 özetinin ilk 8 hanesi.</summary>
    static string MachineSerial() =>
        "MYG-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName)))[..8];

    public string[] Strings => [Manufacturer, Model, Description, Version, Uri, Serial];
}

/// <summary>
/// Android Open Accessory el sıkışması (AOA v1/v2): GET_PROTOCOL (51) → SEND_STRING (52) ×6 → START (53).
/// Başarılı START'tan sonra telefon USB'den düşer ve Google 18D1:2D00 (adb açıksa 2D01) kimliğiyle geri gelir.
/// </summary>
public static class AoaProtocol
{
    public const ushort GoogleVid = 0x18D1;
    public const byte GetProtocol = 51, SendString = 52, Start = 53;
    const byte VendorIn = 0xC0, VendorOut = 0x40;

    /// <summary>18D1:2D00–2D05: aksesuar (±adb, ±ses) kimlikleri.</summary>
    public static bool IsAccessoryMode(ushort vid, ushort pid) => vid == GoogleVid && pid is >= 0x2D00 and <= 0x2D05;

    /// <summary>Yaygın Android üretici VID'leri — yalnız bunlara el sıkışma denenir (klavye/fare/disk gibi cihazlara dokunulmaz).</summary>
    public static readonly IReadOnlySet<ushort> AndroidVendorIds = new HashSet<ushort>
    {
        0x18D1, // Google
        0x04E8, // Samsung
        0x2717, // Xiaomi
        0x12D1, // Huawei / Honor
        0x22D9, // OPPO / realme
        0x2A70, // OnePlus
        0x2D95, // vivo
        0x22B8, // Motorola
        0x1004, // LG
        0x0FCE, // Sony
        0x17EF, // Lenovo
        0x0BB4, // HTC
        0x19D2, // ZTE
        0x0B05, // ASUS
        0x2E04, // HMD / Nokia
        0x1949, // Amazon
        0x0E8D, // MediaTek (birçok tablet)
        0x2207, // Rockchip (birçok tablet)
        0x1F3A, // Allwinner (birçok tablet)
        0x29A9, // Nothing
        0x1EBF, // Coolpad
        0x05C6, // Qualcomm (bazı jenerik cihazlar)
    };

    /// <summary>El sıkışmayı yapar; cihazın AOA protokol sürümünü döner. Desteklemiyorsa <see cref="NotSupportedException"/>.</summary>
    public static int Handshake(IUsbControl usb, AccessoryIdentity id)
    {
        Span<byte> buf = stackalloc byte[2];
        int n = usb.ControlIn(VendorIn, GetProtocol, 0, 0, buf);
        int protocol = n >= 2 ? buf[0] | buf[1] << 8 : 0;
        if (protocol < 1) throw new NotSupportedException("Cihaz Android aksesuar modunu desteklemiyor.");

        var strings = id.Strings;
        for (ushort i = 0; i < strings.Length; i++) usb.ControlOut(VendorOut, SendString, 0, i, Encode(strings[i]));
        usb.ControlOut(VendorOut, Start, 0, 0, ReadOnlySpan<byte>.Empty);
        return protocol;
    }

    /// <summary>AOA dizeleri null ile biten UTF-8'dir.</summary>
    public static byte[] Encode(string s)
    {
        var b = new byte[Encoding.UTF8.GetByteCount(s) + 1];
        Encoding.UTF8.GetBytes(s, b);
        return b;
    }

    /// <summary>USB kurulum paketi (8 bayt, little-endian).</summary>
    public static void WriteSetup(Span<byte> dst, byte requestType, byte request, ushort value, ushort index, ushort length)
    {
        dst[0] = requestType; dst[1] = request;
        dst[2] = (byte)value; dst[3] = (byte)(value >> 8);
        dst[4] = (byte)index; dst[5] = (byte)(index >> 8);
        dst[6] = (byte)length; dst[7] = (byte)(length >> 8);
    }
}
