using System.IO;
using System.Windows;

namespace MyG.MobileMonitor.Services;

/// <summary>Yakalanmayan hataları crash.log'a yazar. Arayüz hatasında program açık kalır.</summary>
static class CrashLog
{
    static readonly object Gate = new();
    static string _file = "";

    public static void Install(Application app, string folder)
    {
        _file = Path.Combine(folder, "crash.log");
        app.DispatcherUnhandledException += (_, e) => { Write("Arayüz", e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("Program", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Write("Görev", e.Exception); e.SetObserved(); };
    }

    static void Write(string source, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                if (File.Exists(_file) && new FileInfo(_file).Length > 1_000_000) File.Move(_file, _file + ".old", true);
                File.AppendAllText(_file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{source}] {ex}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
