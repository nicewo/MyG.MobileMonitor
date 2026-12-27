namespace MyG.MobileMonitor.Screens;

/// <summary>Fiziksel piksel cinsinden dikdörtgen (sanal masaüstü koordinatı; negatif olabilir).</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>Bağlı ekran. <see cref="Id"/> Windows aygıt adıdır (<c>\\.\DISPLAY1</c>); motor da aynı adı kullanır.</summary>
public sealed record ScreenArea(string Id, PixelRect Bounds, PixelRect Work, bool Primary, double Scale = 1);

/// <summary>Taşınan pencere. <see cref="Placed"/>, taşıma bittiğinde pencerenin gerçekten aldığı yerdir.</summary>
public sealed record MovedWindow(nint Handle, uint ProcessId, PixelRect Original, bool Maximized, ScreenArea From, PixelRect Placed);

/// <summary>Pencere yerleşimi hesapları. Windows çağrısı yoktur.</summary>
public static class WindowLayout
{
    /// <summary>Pencere çerçevesi yuvarlamaları yüzünden bu kadar piksellik fark "taşındı" sayılmaz.</summary>
    public const int Tolerance = 2;

    /// <summary>
    /// Pencerenin <paramref name="to"/> üzerindeki yeri: göreli konum korunur, boyut ölçek farkına uyarlanır,
    /// çalışma alanına sığmayan küçültülür. Sonuç her zaman tamamen çalışma alanının içindedir.
    /// </summary>
    public static PixelRect Place(PixelRect window, ScreenArea from, ScreenArea to)
    {
        double k = to.Scale / from.Scale;
        int w = Math.Min((int)Math.Round(window.Width * k), to.Work.Width), h = Math.Min((int)Math.Round(window.Height * k), to.Work.Height);
        return new(Along(window.X, window.Width, from.Work.X, from.Work.Width, to.Work.X, to.Work.Width, w),
                   Along(window.Y, window.Height, from.Work.Y, from.Work.Height, to.Work.Y, to.Work.Height, h), w, h);
    }

    /// <summary>Boş alandaki göreli konum (0 = başa yaslı, 1 = sona yaslı) yeni ekrana taşınır.</summary>
    static int Along(int pos, int size, int from, int fromSize, int to, int toSize, int newSize)
    {
        int free = fromSize - size;
        double f = free <= 0 ? 0 : Math.Clamp((pos - from) / (double)free, 0, 1);
        return to + (int)Math.Round(f * (toSize - newSize));
    }

    /// <summary>Geri dönüş yeri: ek ekran aynı boyuttaysa eski yerin aynısı (ekran kaymışsa onunla kayar), değilse yeniden yerleştirilir.</summary>
    public static PixelRect Back(MovedWindow w, ScreenArea now) =>
        now.Work.Width == w.From.Work.Width && now.Work.Height == w.From.Work.Height
            ? w.Original with { X = w.Original.X - w.From.Work.X + now.Work.X, Y = w.Original.Y - w.From.Work.Y + now.Work.Y }
            : Place(w.Original, w.From, now);

    /// <summary>Kullanıcı pencereyi bizim koyduğumuz yerde bıraktı mı. <paramref name="current"/> null: pencere kapandı ya da küçültüldü.</summary>
    public static bool IsUntouched(MovedWindow w, PixelRect? current, bool maximized) =>
        current is { } c && maximized == w.Maximized
        && Near(c.X, w.Placed.X) && Near(c.Y, w.Placed.Y) && Near(c.Width, w.Placed.Width) && Near(c.Height, w.Placed.Height);

    static bool Near(int a, int b) => Math.Abs(a - b) <= Tolerance;

    /// <summary>İmleç <paramref name="from"/> üzerindeyse yeni ekrandaki karşılığı; değilse null (dokunulmaz).</summary>
    public static (int X, int Y)? MoveCursor(int x, int y, PixelRect from, PixelRect to) => !from.Contains(x, y) ? null
        : (to.X + (int)((long)(x - from.X) * to.Width / from.Width), to.Y + (int)((long)(y - from.Y) * to.Height / from.Height));
}
