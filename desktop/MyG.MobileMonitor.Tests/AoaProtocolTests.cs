using MyG.MobileMonitor.Services.Aoa;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class AoaProtocolTests
{
    sealed class FakeUsb(int protocol) : IUsbControl
    {
        public List<(byte Type, byte Req, ushort Index, byte[] Data)> Out { get; } = new();
        public int ControlIn(byte requestType, byte request, ushort value, ushort index, Span<byte> data)
        {
            Assert.Equal((byte)0xC0, requestType);
            Assert.Equal(AoaProtocol.GetProtocol, request);
            data[0] = (byte)protocol; data[1] = (byte)(protocol >> 8);
            return 2;
        }
        public void ControlOut(byte requestType, byte request, ushort value, ushort index, ReadOnlySpan<byte> data) =>
            Out.Add((requestType, request, index, data.ToArray()));
    }

    static readonly AccessoryIdentity Id = new("MYG TECH", "MyG MobileMonitor", "d", "1.2.3", "https://x", "S");

    [Fact]
    public void Sends_six_strings_then_start()
    {
        var usb = new FakeUsb(2);
        Assert.Equal(2, AoaProtocol.Handshake(usb, Id));
        Assert.Equal(7, usb.Out.Count);
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal((byte)0x40, usb.Out[i].Type);
            Assert.Equal(AoaProtocol.SendString, usb.Out[i].Req);
            Assert.Equal(i, usb.Out[i].Index);
            Assert.Equal(0, usb.Out[i].Data[^1]);
        }
        Assert.Equal("MYG TECH\0"u8.ToArray(), usb.Out[0].Data);
        Assert.Equal(AoaProtocol.Start, usb.Out[6].Req);
        Assert.Empty(usb.Out[6].Data);
    }

    [Fact]
    public void Non_accessory_device_gets_no_strings()
    {
        var usb = new FakeUsb(0);
        Assert.Throws<NotSupportedException>(() => AoaProtocol.Handshake(usb, Id));
        Assert.Empty(usb.Out);
    }

    [Fact]
    public void Setup_packet_is_little_endian()
    {
        var b = new byte[8];
        AoaProtocol.WriteSetup(b, 0x40, 52, 0x0102, 0x0304, 0x0506);
        Assert.Equal(new byte[] { 0x40, 52, 0x02, 0x01, 0x04, 0x03, 0x06, 0x05 }, b);
    }

    [Theory]
    [InlineData(0x18D1, 0x2D00, true)]
    [InlineData(0x18D1, 0x2D01, true)]
    [InlineData(0x18D1, 0x4EE1, false)]
    [InlineData(0x04E8, 0x2D00, false)]
    public void Detects_accessory_ids(int vid, int pid, bool expected) =>
        Assert.Equal(expected, AoaProtocol.IsAccessoryMode((ushort)vid, (ushort)pid));

    [Fact]
    public void Pc_identity_matches_android_filter_and_hides_machine_name()
    {
        var id = AccessoryIdentity.ForThisPc("1.0.0");
        Assert.Equal("MYG TECH", id.Manufacturer);
        Assert.Equal("MyG MobileMonitor", id.Model);
        Assert.DoesNotContain(Environment.MachineName, id.Serial);
        Assert.Matches("^MYG-[0-9A-F]{8}$", id.Serial);
    }
}
