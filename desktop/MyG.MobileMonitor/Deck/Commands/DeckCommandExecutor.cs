using System.Diagnostics;
using System.Runtime.InteropServices;
using MyG.MobileMonitor.Deck.Protocol;

namespace MyG.MobileMonitor.Deck.Commands;

/// <summary>Deck komutlarını çalıştırır. Bağlantı, komutu yalnız profildeki widget'a ve cihazın kontrol iznine göre geçirir.</summary>
public interface IDeckCommandExecutor
{
    /// <summary>Komutu çalıştırır; başarısızsa kullanıcıya gösterilecek mesajla <see cref="InvalidOperationException"/> atar.</summary>
    void Execute(DeckCommand command);
    /// <param name="owner">Komutu gönderen bağlantı; geçici durumlar ("yalnız bunu duy") onunla birlikte biter.</param>
    void Execute(DeckCommand command, object owner) => Execute(command);
    /// <summary>Bağlantı kapandı: açık bıraktığı geçici durumlar geri alınır.</summary>
    void Closed(object owner) { }
    IReadOnlyList<DeckShortcut> Shortcuts { get; }
    /// <summary>null: bu ortamda pano yok (testler).</summary>
    IClipboardHistory? Clipboard => null;
}

/// <summary>Doğrulanmış komut: hazır eylem ya da kısayol kimliği; <see cref="Value"/> düzey (0-100) ya da pano kaydının kimliği.</summary>
public sealed record DeckCommand(string Action, double? Value = null, string? Target = null)
{
    public const string SetVolume = "volume.set", ToggleMic = "mic.toggle", SetBrightness = "brightness.set", PasteClip = "clipboard.paste", MixerSet = "mixer.set", MixerMute = "mixer.mute", MixerSolo = "mixer.solo", SelectOutput = "output.select";
    /// <summary>Sesi komutu gönderen tablete verir; cihazı bildiği için bunu <see cref="Host.DeckConnection"/> çalıştırır.</summary>
    public const string SelectTablet = "output.tablet";

    /// <summary>Karıştırıcı düğmesi hangi uygulama için: <c>set:chrome</c>, <c>mute:chrome</c>, <c>solo:chrome</c>.</summary>
    static readonly System.Text.RegularExpressions.Regex MixerCommand = new(@"^(set|mute|solo):([\w .()+-]{1,64})\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    /// <summary>Windows ses çıkışı kimliği; o an listede olup olmadığına <see cref="DeckOutputs.Select"/> bakar.</summary>
    static readonly System.Text.RegularExpressions.Regex OutputCommand = new(@"^select:(\{[0-9.]{1,32}\}\.\{[0-9A-Fa-f-]{36}\})\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Tablette onay istenmesi gereken eylem (kapatma, uyku…).</summary>
    public bool NeedsConfirm => DeckCatalog.Find(Action)?.Confirm == true;

    /// <summary>
    /// Widget'ın gönderebileceği komutlar burada sabittir. İstemci eylem kimliği değil, widget'ının bir düğmesini söyler;
    /// eylem PC'deki profilden okunur.
    /// </summary>
    public static DeckCommand? Resolve(DeckWidget w, string command, double? value)
    {
        double? level = value is { } v && double.IsFinite(v) ? Math.Clamp(v, 0, 100) : null;
        if (w.Type == DeckWidgetTypes.Mixer && MixerCommand.Match(command) is { Success: true } m)
            return m.Groups[1].Value switch
            {
                "mute" => new(MixerMute, null, m.Groups[2].Value),
                "solo" => new(MixerSolo, null, m.Groups[2].Value),
                _ => level is not null ? new(MixerSet, level, m.Groups[2].Value) : null,
            };
        if (w.Type == DeckWidgetTypes.Outputs && OutputCommand.Match(command) is { Success: true } o) return new(SelectOutput, null, o.Groups[1].Value);
        return (w.Type, command) switch
        {
            (DeckWidgetTypes.Outputs, "tablet") => new(SelectTablet),
            (DeckWidgetTypes.Action, "run") when w.Action is not null => new(w.Action),
            (DeckWidgetTypes.Media, "previous" or "playPause" or "next") => new("media." + command),
            (DeckWidgetTypes.Volume, "set") when level is not null => new(SetVolume, level),
            (DeckWidgetTypes.Volume, "mute") => new("volume.mute"),
            (DeckWidgetTypes.Mic, "toggle") => new(ToggleMic),
            (DeckWidgetTypes.Brightness, "set") when level is not null => new(SetBrightness, level),
            (DeckWidgetTypes.Clipboard, "paste") when value is >= 0 and < long.MaxValue => new(PasteClip, value),
            _ => null,
        };
    }
}

public sealed class DeckCommandExecutor(DeckShortcutStore shortcuts, IClipboardHistory? clipboard = null, Action<string>? log = null, AudioMixer? mixer = null, DeckOutputs? outputs = null) : IDeckCommandExecutor
{
    public IReadOnlyList<DeckShortcut> Shortcuts => shortcuts.GetAll();
    public IClipboardHistory? Clipboard => clipboard;

    public void Closed(object owner) => mixer?.Release(owner);

    public void Execute(DeckCommand c) => Execute(c, this);

    public void Execute(DeckCommand c, object owner)
    {
        try
        {
            if (c.Target is { } target) RunAudio(c, target, owner);
            else Run(c);
        }
        catch (Exception ex) when (ex is COMException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Komut çalıştırılamadı: " + ex.Message, ex);
        }
    }

    /// <summary>Hedefi olan komutlar: bir uygulamanın sesi ya da bir ses çıkışı.</summary>
    void RunAudio(DeckCommand c, string target, object owner)
    {
        const string notReady = "Ses denetimi hazır değil.";
        if (c.Action == DeckCommand.SelectOutput) { (outputs ?? throw new InvalidOperationException(notReady)).Select(target); return; }
        var m = mixer ?? throw new InvalidOperationException(notReady);
        switch (c.Action)
        {
            case DeckCommand.MixerSet: m.SetVolume(target, c.Value ?? 0); break;
            case DeckCommand.MixerMute: m.ToggleMute(target); break;
            case DeckCommand.MixerSolo: m.ToggleSolo(target, owner); break;
            default: throw new InvalidOperationException("PC bu eylemi tanımıyor.");
        }
    }

    void Run(DeckCommand c)
    {
        if (c.Action.StartsWith(DeckShortcutStore.ActionPrefix, StringComparison.Ordinal))
        {
            RunShortcut(shortcuts.Get(c.Action[DeckShortcutStore.ActionPrefix.Length..]) ?? throw new InvalidOperationException("Bu kısayol PC'den silinmiş."));
            return;
        }
        if (DeckCatalog.Find(c.Action)?.Keys is { } keys)
        {
            SendKeys(keys);
            return;
        }
        var sys = Environment.SystemDirectory;
        switch (c.Action)
        {
            case DeckCommand.SetVolume: AudioEndpoint.SetSpeakerVolume(c.Value ?? 0); break;
            case DeckCommand.ToggleMic:
                if (!AudioEndpoint.ToggleMicrophoneMute()) throw new InvalidOperationException("PC'de mikrofon bulunamadı.");
                break;
            case DeckCommand.SetBrightness:
                if (!DisplayBrightness.Set((int)(c.Value ?? 0))) throw new InvalidOperationException("Bu ekranın parlaklığı Windows'tan ayarlanamıyor.");
                break;
            case DeckCommand.PasteClip: (clipboard ?? throw new InvalidOperationException("Pano hazır değil.")).Paste((long)(c.Value ?? 0)); break;
            case "screen.off": PostMessage(0xFFFF, 0x0112, 0xF170, 2); break;
            case "app.browser": Open("https://www.google.com/"); break;
            case "app.calculator": Open(Path.Combine(sys, "calc.exe")); break;
            case "app.notepad": Open(Path.Combine(sys, "notepad.exe")); break;
            case "app.terminal":
                var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\wt.exe");
                Open(File.Exists(wt) ? wt : Path.Combine(sys, @"WindowsPowerShell\v1.0\powershell.exe"));
                break;
            case "power.lock": if (!LockWorkStation()) throw new InvalidOperationException("PC kilitlenemedi."); break;
            case "power.sleep": System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); break;
            case "power.restart": Shutdown("/r /t 30"); break;
            case "power.shutdown": Shutdown("/s /t 30"); break;
            case "power.cancel": Shutdown("/a"); break;
            default: throw new InvalidOperationException("PC bu eylemi tanımıyor.");
        }
    }

    int _macroRunning;

    /// <summary>Adımlar arka planda sırayla çalışır; tablet beklemez. Aynı anda tek zincir çalışır, hata zinciri durdurur.</summary>
    void RunMacro(DeckShortcut macro)
    {
        foreach (var step in macro.Steps ?? [])
            if (step.StartsWith(DeckShortcutStore.ActionPrefix, StringComparison.Ordinal))
            {
                var s = shortcuts.Get(step[DeckShortcutStore.ActionPrefix.Length..]) ?? throw new InvalidOperationException($"'{macro.Title}' içindeki bir kısayol silinmiş.");
                if (s.Kind == DeckShortcutKind.Macro) throw new InvalidOperationException("Bir zincir başka bir zinciri çalıştıramaz.");
            }
        if (Interlocked.Exchange(ref _macroRunning, 1) == 1) throw new InvalidOperationException("Önceki işlem dizisi hâlâ çalışıyor.");
        _ = Task.Run(async () =>
        {
            try
            {
                foreach (var step in macro.Steps ?? [])
                {
                    if (step.StartsWith(DeckShortcutStore.WaitPrefix, StringComparison.Ordinal)) { await Task.Delay(int.Parse(step.AsSpan(DeckShortcutStore.WaitPrefix.Length))); continue; }
                    Execute(new DeckCommand(step));
                    await Task.Delay(400);   // pencere açılsın, tuşlar birbirine karışmasın
                }
            }
            catch (InvalidOperationException ex) { log?.Invoke($"Deck: '{macro.Title}' yarıda kaldı: {ex.Message}"); }
            finally { Volatile.Write(ref _macroRunning, 0); }
        });
    }

    void RunShortcut(DeckShortcut s)
    {
        switch (s.Kind)
        {
            case DeckShortcutKind.Macro: RunMacro(s); break;
            case DeckShortcutKind.Text: KeyCombo.TypeText(s.Target); break;
            case DeckShortcutKind.Keys: SendKeys(s.Target); break;
            case DeckShortcutKind.Url: Open(s.Target); break;
            case DeckShortcutKind.Folder when !Directory.Exists(s.Target):
            case DeckShortcutKind.App when !File.Exists(s.Target):
                throw new InvalidOperationException($"'{s.Title}' PC'de bulunamadı.");
            default: Open(s.Target); break;
        }
    }

    static void SendKeys(string keys)
    {
        if (!KeyCombo.TryParseSequence(keys, out var combos)) throw new InvalidOperationException("Tuş birleşimi geçersiz.");
        for (int i = 0; i < combos.Count; i++)
        {
            if (i > 0) Thread.Sleep(60);
            combos[i].Send();
        }
    }

    /// <summary>
    /// Bu uygulama yönetici olarak çalışır; doğrudan başlatılan program da yönetici olurdu. Gezgin üzerinden açmak
    /// programı oturumdaki kullanıcının normal yetkisiyle başlatır.
    /// </summary>
    static void Open(string target)
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var p = Process.Start(new ProcessStartInfo(explorer, $"\"{target}\"") { UseShellExecute = false });
    }

    static void Shutdown(string args)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), args) { UseShellExecute = false, CreateNoWindow = true });
    }

    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostMessage(nint hwnd, uint msg, nint w, nint l);
}
