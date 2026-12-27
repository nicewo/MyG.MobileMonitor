using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MyG.MobileMonitor.Services;

/// <summary>Bir ağ bağdaştırıcısının adres seçimi için gereken bilgileri.</summary>
public sealed record LocalInterface(string Description, bool IsUp, bool HasGateway, IReadOnlyList<IPAddress> Addresses);

/// <summary>PC'nin tabletten ulaşılabilecek adresleri ve bir bağlantının USB kablo ağından gelip gelmediği.</summary>
public static class LocalAddresses
{
    public const int Max = 8;

    static readonly object Gate = new();
    static (long At, List<LocalInterface> Items)? _cache;

    /// <summary>Android USB tethering bağdaştırıcısı: RNDIS ("Remote NDIS…") ya da NCM ("UsbNcm Host Device").</summary>
    public static bool IsUsbTether(string description) =>
        description.Contains("NDIS", StringComparison.OrdinalIgnoreCase) || description.Contains("Android", StringComparison.OrdinalIgnoreCase)
        || description.Contains("UsbNcm", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Ağ geçidi olan ya da USB kabloya ait IPv4 adresleri; önce yerel ağ, sonra kablo. Sanal makine ağları (ağ geçidi yok) ve
    /// 169.254 adresleri elenir. Sıra sabittir: değişmeyen liste tablete yeniden gönderilmez.
    /// </summary>
    public static List<string> Pick(IEnumerable<LocalInterface> interfaces) => interfaces
        .Where(i => i.IsUp && (i.HasGateway || IsUsbTether(i.Description)))
        .SelectMany(i => i.Addresses.Where(IsUsable).Select(a => (Usb: IsUsbTether(i.Description), Text: a.ToString())))
        .OrderBy(a => a.Usb).ThenBy(a => a.Text, StringComparer.Ordinal)
        .Select(a => a.Text).Distinct().Take(Max).ToList();

    public static bool IsOnUsb(IPAddress local, IEnumerable<LocalInterface> interfaces)
    {
        if (local.IsIPv4MappedToIPv6) local = local.MapToIPv4();
        return interfaces.Any(i => IsUsbTether(i.Description) && i.Addresses.Contains(local));
    }

    public static List<string> Current() => Pick(Read());
    public static bool IsOnUsb(IPAddress local) => IsOnUsb(local, Read());

    static bool IsUsable(IPAddress a) => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal);

    /// <summary>Kısa süre saklanır: her yoklamada her cihaz için sorulur.</summary>
    static List<LocalInterface> Read()
    {
        lock (Gate)
        {
            if (_cache is { } c && Environment.TickCount64 - c.At < 2000) return c.Items;
            var items = new List<LocalInterface>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        var p = ni.GetIPProperties();
                        items.Add(new(ni.Description, ni.OperationalStatus == OperationalStatus.Up && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback,
                            p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)),
                            p.UnicastAddresses.Select(u => u.Address).ToList()));
                    }
                    catch (NetworkInformationException) { }   // kablo tam o sırada çekildi
                }
            }
            catch (NetworkInformationException) { }
            _cache = (Environment.TickCount64, items);
            return items;
        }
    }
}
