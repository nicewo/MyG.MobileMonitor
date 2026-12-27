using System.Net;
using System.Text;
using MyG.MobileMonitor.Deck.Protocol;
using MyG.MobileMonitor.Devices;
using MyG.MobileMonitor.Services;
using Xunit;

namespace MyG.MobileMonitor.Tests;

/// <summary>Kablodan Wi-Fi'ye geçiş: PC'nin bildirdiği adresler, bağlantı türü ve kablo çekmenin hata sayılmaması.</summary>
public sealed class LinkTransportTests
{
    static LocalInterface If(string description, bool up, bool gateway, params string[] ips) => new(description, up, gateway, ips.Select(IPAddress.Parse).ToList());

    static readonly LocalInterface[] Pc =
    [
        If("Remote NDIS based Internet Sharing Device", true, true, "192.168.42.10"),
        If("Intel(R) Wi-Fi 6 AX201", true, true, "192.168.1.20", "fe80::1"),
        If("Hyper-V Virtual Ethernet Adapter", true, false, "172.20.0.1"),
        If("Realtek PCIe GbE", false, true, "10.0.0.5"),
        If("Bluetooth Device", true, true, "169.254.3.4"),
    ];

    [Fact]
    public void Lan_comes_first_and_unreachable_addresses_are_left_out() =>
        Assert.Equal(["192.168.1.20", "192.168.42.10"], LocalAddresses.Pick(Pc));

    [Fact]
    public void Usb_network_without_gateway_is_still_listed() =>
        Assert.Equal(["192.168.42.10"], LocalAddresses.Pick([If("UsbNcm Host Device", true, false, "192.168.42.10")]));

    [Fact]
    public void Order_does_not_depend_on_the_adapter_order_and_the_list_is_limited()
    {
        Assert.Equal(LocalAddresses.Pick(Pc), LocalAddresses.Pick(Enumerable.Reverse(Pc)));
        Assert.Equal(LocalAddresses.Max, LocalAddresses.Pick([If("Lan", true, true, Enumerable.Range(1, 20).Select(i => $"10.0.0.{i}").ToArray())]).Count);
    }

    [Theory]
    [InlineData("192.168.42.10", true)] [InlineData("::ffff:192.168.42.10", true)] [InlineData("192.168.1.20", false)] [InlineData("127.0.0.1", false)]
    public void Transport_is_known_from_the_local_address(string local, bool usb) => Assert.Equal(usb, LocalAddresses.IsOnUsb(IPAddress.Parse(local), Pc));

    [Fact]
    public void Pulling_the_cable_is_not_a_lost_tether()
    {
        var t = new TetherLoss();
        Assert.False(t.IsLost("S", true));
        Assert.False(t.IsLost("S", false));             // ağ gitti, adb cihazı hâlâ gösteriyor
        t.RetainOnly(new HashSet<string>());            // sonraki tarama: cihaz da yok
        Assert.False(t.IsLost("S", false));             // yeniden takıldı, ağ daha açılmadı
    }

    [Fact]
    public void Tether_closed_while_the_cable_stays_is_lost_on_the_second_scan()
    {
        var t = new TetherLoss();
        Assert.False(t.IsLost("S", false));
        Assert.True(t.IsLost("S", false));
        Assert.False(t.IsLost("S", false));             // sayaç baştan
        Assert.False(t.IsLost("S", true));
        Assert.False(t.IsLost("S", false));             // arada ağ geldi
    }

    [Fact]
    public void State_message_carries_addresses_only_when_known()
    {
        static string Json(SessionState s) => Encoding.UTF8.GetString(DeckCodec.Encode(DeckMessageTypes.SessionState, s, TimeProvider.System));
        var state = new SessionState(SessionDisplay.Extend, null, [], true, SessionAudio.Both, []);
        Assert.DoesNotContain("addresses", Json(state));
        Assert.DoesNotContain("wifiMaxKbps", Json(state));
        Assert.Contains("""
            "audioModes":[],"addresses":["192.168.1.20"],"wifiMaxKbps":15000}
            """, Json(state with { Addresses = ["192.168.1.20"], WifiMaxKbps = 15000 }));
    }
}
