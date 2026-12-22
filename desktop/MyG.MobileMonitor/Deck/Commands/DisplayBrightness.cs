using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Deck.Commands;

/// <summary>Dizüstü ekran parlaklığı (WMI, root\wmi). Harici monitörler ve masaüstü PC'ler desteklemez: null döner.</summary>
public static class DisplayBrightness
{
    static dynamic Connect()
    {
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", throwOnError: true)!)!;
        return locator.ConnectServer(".", @"root\wmi");
    }

    public static int? Get()
    {
        try
        {
            foreach (dynamic o in Connect().ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE")) return (int)o.CurrentBrightness;
        }
        catch (Exception ex) when (ex is COMException or TypeLoadException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return null;
    }

    /// <returns>Desteklenmiyorsa false.</returns>
    public static bool Set(int percent)
    {
        try
        {
            foreach (dynamic o in Connect().ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
            {
                o.WmiSetBrightness(0, Math.Clamp(percent, 0, 100));
                return true;
            }
        }
        catch (Exception ex) when (ex is COMException or TypeLoadException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return false;
    }
}
