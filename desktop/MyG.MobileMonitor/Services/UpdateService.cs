using System.Net.Http;
using Velopack;
using Velopack.Sources;

namespace MyG.MobileMonitor.Services;

/// <summary>
/// GitHub Releases üzerinden otomatik güncelleme (Velopack). İnternet yoksa ya da program kurulum dışı
/// (Visual Studio / dotnet run) çalışıyorsa sessizce hiçbir şey yapmaz.
/// </summary>
public sealed class UpdateService
{
    public const string RepositoryUrl = "https://github.com/nicewo/MyG.MobileMonitor";

    readonly UpdateManager _manager = new(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false));
    readonly SemaphoreSlim _gate = new(1, 1);
    UpdateInfo? _pending;

    public bool IsInstalled => _manager.IsInstalled;

    public string CurrentVersion =>
        _manager.CurrentVersion?.ToString() ?? typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "?";

    public string? PendingVersion => _pending?.TargetFullRelease.Version.ToString();

    /// <summary>Yeni sürüm varsa arka planda indirir. Sonuç kullanıcıya gösterilecek kısa metin.</summary>
    public async Task<(bool ready, string message)> CheckAndDownloadAsync()
    {
        if (!IsInstalled) return (false, "Geliştirme derlemesi: güncelleme denetlenmez");
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var (ready, message) = await CheckLockedAsync().ConfigureAwait(false);
            // Daha önce indirilmiş sürüm, sonraki denetim başarısız olsa da kurulmaya hazırdır
            return _pending is not null ? (true, $"v{PendingVersion} hazır") : (ready, message);
        }
        finally { _gate.Release(); }
    }

    async Task<(bool ready, string message)> CheckLockedAsync()
    {
        try
        {
            var info = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info is null) return (false, $"Güncel (v{CurrentVersion})");
            if (_pending is not null && info.TargetFullRelease.Version <= _pending.TargetFullRelease.Version) return (true, "");
            await _manager.DownloadUpdatesAsync(info).ConfigureAwait(false);
            _pending = info;
            return (true, $"v{PendingVersion} hazır");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return (false, "Güncelleme denetlenemedi (internet yok olabilir)");
        }
        catch (Exception ex)
        {
            return (false, "Güncelleme hatası: " + ex.Message);
        }
    }

    public void ApplyAndRestart(params string[] args)
    {
        if (_pending is not null) _manager.ApplyUpdatesAndRestart(_pending, args);
    }

    /// <summary>Program kapanınca indirilen sürümü sessizce kurar (yeniden başlatmadan).</summary>
    public void ApplyOnExit()
    {
        if (_pending is not null) _manager.WaitExitThenApplyUpdates(_pending, silent: true, restart: false);
    }
}
