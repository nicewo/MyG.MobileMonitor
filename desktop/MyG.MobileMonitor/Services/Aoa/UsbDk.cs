using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Services.Aoa;

public sealed record UsbDkDeviceInfo(int Index, string DeviceId, string InstanceId, ushort Vid, ushort Pid, byte DeviceClass)
{
    public string VidPid => $"{Vid:X4}:{Pid:X4}";
}

/// <summary>
/// UsbDkHelper.dll (x64) sarmalayıcısı. Yapı düzenleri UsbDk/libusb başlıklarıyla aynıdır:
/// USB_DK_DEVICE_INFO = 2×WCHAR[200] + 3×ULONG64 + USB_DEVICE_DESCRIPTOR(18, pack 1) → 8'e hizalı 848 bayt.
/// USB_DK_TRANSFER_REQUEST = 6×ULONG64 + {BytesTransferred, UsbdStatus, IsoResults} → 72 bayt.
/// </summary>
public static class UsbDkNative
{
    const string Dll = "UsbDkHelper.dll";
    internal const int DeviceInfoSize = 848, IdSize = 800, DescriptorOffset = 824;
    internal const int RequestSize = 72;

    static UsbDkNative() => NativeLibrary.SetDllImportResolver(typeof(UsbDkNative).Assembly, Resolve);

    static IntPtr Resolve(string name, Assembly asm, DllImportSearchPath? path) =>
        name == Dll && NativeLibrary.TryLoad(UsbDkInstaller.HelperDllPath, out var h) ? h : IntPtr.Zero;

    [DllImport(Dll, SetLastError = true)] static extern int UsbDk_GetDevicesList(out IntPtr devices, out uint count);
    [DllImport(Dll)] static extern void UsbDk_ReleaseDevicesList(IntPtr devices);
    [DllImport(Dll, SetLastError = true)] internal static extern IntPtr UsbDk_StartRedirect(IntPtr deviceId);
    [DllImport(Dll, SetLastError = true)] internal static extern int UsbDk_StopRedirect(IntPtr handle);
    [DllImport(Dll, SetLastError = true)] internal static extern int UsbDk_WritePipe(IntPtr handle, IntPtr request, IntPtr overlapped);
    [DllImport(Dll, SetLastError = true)] internal static extern int UsbDk_ReadPipe(IntPtr handle, IntPtr request, IntPtr overlapped);
    [DllImport(Dll, SetLastError = true)] internal static extern IntPtr UsbDk_GetRedirectorSystemHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)] internal static extern IntPtr CreateEventW(IntPtr attr, int manual, int initial, IntPtr name);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern int CancelIoEx(IntPtr h, IntPtr ovl);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern int CloseHandle(IntPtr h);

    /// <summary>UsbDk'nin gördüğü USB cihazları. Hiçbirini ele geçirmez.</summary>
    public static List<UsbDkDeviceInfo> ListDevices()
    {
        if (UsbDk_GetDevicesList(out var arr, out var count) == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "UsbDk cihaz listesi alınamadı");
        try
        {
            var list = new List<UsbDkDeviceInfo>((int)count);
            for (int i = 0; i < count; i++)
            {
                var p = arr + i * DeviceInfoSize;
                var d = p + DescriptorOffset;
                list.Add(new(i, Marshal.PtrToStringUni(p) ?? "", Marshal.PtrToStringUni(p + IdSize / 2) ?? "",
                    (ushort)Marshal.ReadInt16(d, 8), (ushort)Marshal.ReadInt16(d, 10), Marshal.ReadByte(d, 4)));
            }
            return list;
        }
        finally { UsbDk_ReleaseDevicesList(arr); }
    }

    /// <summary>Listedeki cihazı geçici olarak ele geçirir (sürücüsü değişmez; Dispose'da eski sürücü döner).</summary>
    public static UsbDkDevice Open(UsbDkDeviceInfo info)
    {
        // StartRedirect, liste elemanındaki USB_DK_DEVICE_ID yapısını ister: kimliği yeniden doldurulmuş bir kopya gönderilir.
        var id = Marshal.AllocHGlobal(IdSize);
        try
        {
            WriteWide(id, info.DeviceId, 200);
            WriteWide(id + IdSize / 2, info.InstanceId, 200);
            var h = UsbDk_StartRedirect(id);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error(), $"{info.VidPid} ele geçirilemedi");
            return new UsbDkDevice(h);
        }
        finally { Marshal.FreeHGlobal(id); }
    }

    static void WriteWide(IntPtr dst, string s, int chars)
    {
        var buf = new char[chars];
        s.AsSpan(0, Math.Min(s.Length, chars - 1)).CopyTo(buf);
        Marshal.Copy(buf, 0, dst, chars);
    }
}

/// <summary>Ele geçirilmiş cihaz. Kontrol aktarımları UsbDk biçiminde: tampon = 8 bayt kurulum paketi + veri.</summary>
public sealed class UsbDkDevice : IUsbControl, IDisposable
{
    const int TransferFailure = 0, TransferSuccessAsync = 2;
    const uint TimeoutMs = 2000;
    IntPtr _h;

    internal UsbDkDevice(IntPtr handle) => _h = handle;

    public int ControlIn(byte requestType, byte request, ushort value, ushort index, Span<byte> data)
    {
        var got = Transfer(requestType, request, value, index, data.Length, null, read: true);
        got.AsSpan(0, Math.Min(got.Length, data.Length)).CopyTo(data);
        return got.Length;
    }

    public void ControlOut(byte requestType, byte request, ushort value, ushort index, ReadOnlySpan<byte> data) =>
        Transfer(requestType, request, value, index, data.Length, data.ToArray(), read: false);

    byte[] Transfer(byte rt, byte rq, ushort value, ushort index, int length, byte[]? payload, bool read)
    {
        ObjectDisposedException.ThrowIf(_h == IntPtr.Zero, this);
        int total = 8 + length;
        var buf = Marshal.AllocHGlobal(total);
        var req = Marshal.AllocHGlobal(UsbDkNative.RequestSize);
        var ovl = Marshal.AllocHGlobal(32);
        var ev = UsbDkNative.CreateEventW(IntPtr.Zero, 1, 0, IntPtr.Zero);
        try
        {
            Span<byte> setup = stackalloc byte[8];
            AoaProtocol.WriteSetup(setup, rt, rq, value, index, (ushort)length);
            Marshal.Copy(setup.ToArray(), 0, buf, 8);
            if (payload is { Length: > 0 }) Marshal.Copy(payload, 0, buf + 8, payload.Length);

            for (int o = 0; o < UsbDkNative.RequestSize; o += 8) Marshal.WriteInt64(req, o, 0);
            Marshal.WriteInt64(req, 0, 0);               // EndpointAddress: 0 (kontrol)
            Marshal.WriteIntPtr(req, 8, buf);            // Buffer
            Marshal.WriteInt64(req, 16, total);          // BufferLength
            Marshal.WriteInt64(req, 24, 0);              // TransferType: ControlTransferType
            for (int o = 0; o < 32; o += 8) Marshal.WriteInt64(ovl, o, 0);
            Marshal.WriteIntPtr(ovl, 24, ev);            // OVERLAPPED.hEvent

            int r = read ? UsbDkNative.UsbDk_ReadPipe(_h, req, ovl) : UsbDkNative.UsbDk_WritePipe(_h, req, ovl);
            if (r == TransferFailure) throw new Win32Exception(Marshal.GetLastWin32Error(), $"USB istek {rq} başarısız");
            if (r == TransferSuccessAsync && UsbDkNative.WaitForSingleObject(ev, TimeoutMs) != 0)
            {
                UsbDkNative.CancelIoEx(UsbDkNative.UsbDk_GetRedirectorSystemHandle(_h), ovl);
                UsbDkNative.WaitForSingleObject(ev, 1000);
                throw new TimeoutException($"USB istek {rq} zaman aşımı");
            }
            long status = Marshal.ReadInt64(req, 56);
            if (status != 0) throw new IOException($"USB istek {rq} cihazca reddedildi (USBD 0x{status:X8})");
            long transferred = Marshal.ReadInt64(req, 48);
            if (!read) return [];
            int n = (int)Math.Clamp(transferred > length ? transferred - 8 : transferred, 0, length);
            var result = new byte[n];
            Marshal.Copy(buf + 8, result, 0, n);
            return result;
        }
        finally
        {
            UsbDkNative.CloseHandle(ev);
            Marshal.FreeHGlobal(ovl); Marshal.FreeHGlobal(req); Marshal.FreeHGlobal(buf);
        }
    }

    public void Dispose()
    {
        if (_h == IntPtr.Zero) return;
        UsbDkNative.UsbDk_StopRedirect(_h);
        _h = IntPtr.Zero;
    }
}
