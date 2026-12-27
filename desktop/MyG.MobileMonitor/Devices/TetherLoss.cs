namespace MyG.MobileMonitor.Devices;

/// <summary>
/// Kurulmuş bir USB ağının gerçekten koptuğuna karar verir. Kablo çekilince ağ, cihaz adb listesinden düşmeden kaybolabilir;
/// bu ne hatadır ne de "kullanıcı yeniden bağlansın" durumudur. Kopma, cihaz hâlâ takılıyken art arda iki taramada ağ yoksa sayılır.
/// </summary>
public sealed class TetherLoss
{
    readonly HashSet<string> _missing = new();

    /// <param name="hasNetwork">USB ağı bu taramada var</param>
    public bool IsLost(string serial, bool hasNetwork)
    {
        if (hasNetwork) { _missing.Remove(serial); return false; }
        if (_missing.Add(serial)) return false;
        _missing.Remove(serial);
        return true;
    }

    /// <summary>Kablosu çekilen cihazın sayacı silinir.</summary>
    public void RetainOnly(IReadOnlySet<string> present) => _missing.RemoveWhere(s => !present.Contains(s));
}
