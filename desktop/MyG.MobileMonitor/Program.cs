using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using MyG.MobileMonitor.Services;
using Velopack;

namespace MyG.MobileMonitor;

/// <summary>
/// Giriş noktası:
/// 1) Velopack kurulum/güncelleme/kaldırma kancaları (bu durumlarda program açılmadan çıkar),
/// 2) zaten açıksa mevcut pencereyi öne getirip çıkar (UAC sormadan),
/// 3) yönetici değilse UAC ile kendini yönetici olarak yeniden açar (sanal ekran, güvenlik duvarı, ekran yakalama için şart),
/// 4) WPF.
/// </summary>
public static class Program
{
    public const string ShowEventName = @"Local\MyG.MobileMonitor.Show";

    [STAThread]
    public static int Main(string[] args)
    {
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => Safe(Cleanup.BeforeUninstall))
            .OnBeforeUpdateFastCallback(_ => Safe(() => { Cleanup.StopEngines(); Cleanup.StopAdb(); }))
            .Run();

        // Zaten açık bir kopya varsa onu öne getir
        if (EventWaitHandle.TryOpenExisting(ShowEventName, out var existing))
        {
            existing.Set();
            existing.Dispose();
            return 0;
        }

        if (!IsAdministrator()) return RelaunchAsAdmin(args);

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    static int RelaunchAsAdmin(string[] args)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            Process.Start(psi)?.Dispose();
            return 0;
        }
        catch (Win32Exception)
        {
            MessageBox.Show(
                "Sanal ekran ve ekran paylaşımı için yönetici izni gerekiyor.\nProgram yönetici izni olmadan çalışamaz.",
                "MyG MobileMonitor", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
    }

    static void Safe(Action a)
    {
        try { a(); } catch { /* kurulum/kaldırma kancası asla programı durdurmamalı */ }
    }
}
