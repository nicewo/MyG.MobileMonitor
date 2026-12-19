using System.Text;

namespace MyG.MobileMonitor.Services.Aoa;

/// <summary>
/// Faz 8(a) deneme aracı: takılı Android cihazlarda AOA el sıkışmasını yapar ve cihazın 18D1:2D00/2D01 olarak
/// geri geldiğini doğrular. Yalnız bilinen Android üretici VID'lerine dokunur. Veri yolu kurmaz.
/// </summary>
public static class AoaProbe
{
    public static async Task<string> RunAsync(string appVersion, CancellationToken ct = default)
    {
        if (!UsbDkInstaller.IsInstalled()) return "UsbDk kurulu değil.";
        var sb = new StringBuilder();
        var id = AccessoryIdentity.ForThisPc(appVersion);

        var before = UsbDkNative.ListDevices();
        if (before.FirstOrDefault(d => AoaProtocol.IsAccessoryMode(d.Vid, d.Pid)) is { } already)
            sb.AppendLine($"Bir cihaz zaten aksesuar modunda ({already.VidPid}). Normale dönmesi için kabloyu çıkarıp takın.");

        var candidates = before.Where(d => AoaProtocol.AndroidVendorIds.Contains(d.Vid) && !AoaProtocol.IsAccessoryMode(d.Vid, d.Pid) && d.DeviceClass != 9).ToList();
        if (candidates.Count == 0)
            return sb.Append("Takılı Android cihaz bulunamadı. Telefonu kabloyla takıp (şarj modu yeterli) yeniden deneyin.").ToString();

        int started = 0;
        foreach (var d in candidates)
        {
            try
            {
                int protocol;
                using (var dev = UsbDkNative.Open(d)) protocol = AoaProtocol.Handshake(dev, id);
                sb.AppendLine($"{d.VidPid}: AOA v{protocol}, el sıkışma gönderildi.");
                started++;
            }
            catch (Exception ex) { sb.AppendLine($"{d.VidPid}: {ex.Message}"); }
        }
        if (started == 0) return sb.ToString().TrimEnd();

        for (int i = 0; i < 16; i++)   // telefon USB'den düşüp yeni kimlikle gelir (genelde 1-3 sn)
        {
            await Task.Delay(500, ct);
            var acc = UsbDkNative.ListDevices().Where(x => AoaProtocol.IsAccessoryMode(x.Vid, x.Pid)).ToList();
            if (acc.Count > 0)
            {
                sb.AppendLine($"Başarılı: cihaz aksesuar modunda geri geldi ({string.Join(", ", acc.Select(a => a.VidPid))}).");
                sb.Append("Telefonda uygulama/izin penceresi görünebilir (Android tarafı henüz hazır değil). Kabloyu çıkarıp takınca telefon normale döner.");
                return sb.ToString();
            }
        }
        return sb.Append("El sıkışma gönderildi ama cihaz 8 sn içinde aksesuar kimliğiyle görünmedi (üretici kısıtlaması olabilir).").ToString();
    }
}
