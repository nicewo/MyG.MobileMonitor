using System.Runtime.InteropServices;

namespace MyG.MobileMonitor.Deck.Commands;

/// <summary>"Ctrl+Shift+M" biçimindeki tuş birleşimi: ayrıştırma ve SendInput ile gönderme.</summary>
public sealed class KeyCombo
{
    static readonly Dictionary<string, ushort> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = 0x11, ["Shift"] = 0x10, ["Alt"] = 0x12, ["Win"] = 0x5B,
        ["Enter"] = 0x0D, ["Esc"] = 0x1B, ["Tab"] = 0x09, ["Space"] = 0x20, ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Insert"] = 0x2D,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["PrintScreen"] = 0x2C, ["Pause"] = 0x13, ["."] = 0xBE, [","] = 0xBC, ["-"] = 0xBD, ["="] = 0xBB,
        ["MediaNext"] = 0xB0, ["MediaPrevious"] = 0xB1, ["MediaStop"] = 0xB2, ["MediaPlayPause"] = 0xB3,
        ["VolumeMute"] = 0xAD, ["VolumeDown"] = 0xAE, ["VolumeUp"] = 0xAF,
    };
    // Bu tuşlar genişletilmiş kodla gönderilmezse sayısal tuş takımı gibi algılanır
    static readonly HashSet<ushort> Extended = [0x5B, 0x25, 0x26, 0x27, 0x28, 0x24, 0x23, 0x21, 0x22, 0x2D, 0x2E, 0x2C, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3];
    static readonly HashSet<ushort> Modifiers = [0x10, 0x11, 0x12, 0x5B];

    public IReadOnlyList<ushort> Codes { get; }
    KeyCombo(List<ushort> codes) => Codes = codes;

    /// <summary>Sıfır ya da daha çok değiştirici + tam bir tuş kabul edilir.</summary>
    public static bool TryParse(string? text, out KeyCombo combo)
    {
        combo = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var codes = new List<ushort>();
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (Code(parts[i]) is not { } vk || codes.Contains(vk)) return false;
            if (Modifiers.Contains(vk) == (i == parts.Length - 1)) return false;
            codes.Add(vk);
        }
        combo = new KeyCombo(codes);
        return true;
    }

    /// <summary>Boşlukla ayrılmış ardışık birleşimler: "Ctrl+K Ctrl+C". En çok 4.</summary>
    public static bool TryParseSequence(string? text, out IReadOnlyList<KeyCombo> combos)
    {
        var list = new List<KeyCombo>();
        combos = list;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s*\+\s*", "+").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in parts) { if (!TryParse(p, out var k)) return false; list.Add(k); }
        return list.Count <= 4;
    }

    /// <summary>Metni tuş tuş yazar (pano değişmez). Satır sonu Enter olur.</summary>
    public static void TypeText(string text)
    {
        foreach (var chunk in text.Replace("\r\n", "\n").Chunk(40))
        {
            var input = new List<Input>();
            foreach (char ch in chunk)
                if (ch == '\n') { input.Add(Key(0x0D, false)); input.Add(Key(0x0D, true)); }
                else foreach (uint up in new[] { 0u, 2u }) input.Add(new Input { Type = 1, Ki = new KeybdInput { Scan = ch, Flags = 4 | up } });   // 4: KEYEVENTF_UNICODE
            if (SendInput((uint)input.Count, input.ToArray(), Marshal.SizeOf<Input>()) != input.Count) throw new InvalidOperationException("Windows tuşları kabul etmedi (ekran kilitli olabilir).");
            Thread.Sleep(5);
        }
    }

    static ushort? Code(string p)
    {
        if (Named.TryGetValue(p, out var vk)) return vk;
        if (p.Length == 1 && char.ToUpperInvariant(p[0]) is var c and (>= 'A' and <= 'Z' or >= '0' and <= '9')) return c;
        if (p.Length is 2 or 3 && p[0] is 'F' or 'f' && int.TryParse(p.AsSpan(1), out int f) && f is >= 1 and <= 24) return (ushort)(0x6F + f);
        return null;
    }

    public void Send()
    {
        var input = new Input[Codes.Count * 2];
        for (int i = 0; i < Codes.Count; i++)
        {
            input[i] = Key(Codes[i], false);
            input[^(i + 1)] = Key(Codes[i], true);
        }
        if (SendInput((uint)input.Length, input, Marshal.SizeOf<Input>()) != input.Length)
            throw new InvalidOperationException("Windows tuşları kabul etmedi (ekran kilitli olabilir).");
    }

    static Input Key(ushort vk, bool up) => new()
    {
        Type = 1,
        Ki = new KeybdInput { Vk = vk, Scan = (ushort)MapVirtualKey(vk, 0), Flags = (Extended.Contains(vk) ? 1u : 0) | (up ? 2u : 0) },
    };

    [StructLayout(LayoutKind.Sequential)] struct KeybdInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    // INPUT birliği MOUSEINPUT boyundadır: x64'te toplam 40 bayt
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct Input { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KeybdInput Ki; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
}
