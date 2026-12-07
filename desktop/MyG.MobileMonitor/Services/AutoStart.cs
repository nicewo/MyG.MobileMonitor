using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace MyG.MobileMonitor.Services;

/// <summary>
/// Windows açılışında başlatma. Uygulama yönetici yetkisi istediği için Run kayıt anahtarı yerine
/// "en yüksek yetkiyle" çalışan bir Görev Zamanlayıcı görevi kullanılır (UAC sormaz).
/// Görev XML ile tanımlanır: pilde de başlar, 72 saat süre sınırı yoktur (laptop için önemli).
/// </summary>
public static class AutoStart
{
    const string TaskName = "MyG MobileMonitor";

    public static bool IsEnabled() => Schtasks($"/Query /TN \"{TaskName}\"") == 0;

    public static void Set(bool enabled)
    {
        if (!enabled)
        {
            Schtasks($"/Delete /TN \"{TaskName}\" /F");
            return;
        }

        var exe = SecurityElement.Escape(Environment.ProcessPath!);
        var user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
        var xml = $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>MyG MobileMonitor - tablet/telefon ek monitör paylaşımı</Description></RegistrationInfo>
          <Triggers>
            <LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT10S</Delay></LogonTrigger>
          </Triggers>
          <Principals>
            <Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <AllowHardTerminate>true</AllowHardTerminate>
            <StartWhenAvailable>true</StartWhenAvailable>
            <Enabled>true</Enabled>
            <Priority>5</Priority>
          </Settings>
          <Actions Context="Author">
            <Exec><Command>{exe}</Command><Arguments>--tray</Arguments></Exec>
          </Actions>
        </Task>
        """;
        var tmp = Path.Combine(Path.GetTempPath(), "myg-mobilemonitor-task.xml");
        File.WriteAllText(tmp, xml, Encoding.Unicode);
        try { Schtasks($"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F"); }
        finally { try { File.Delete(tmp); } catch { } }
    }

    static int Schtasks(string args)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
        p.WaitForExit(10000);
        return p.ExitCode;
    }
}
