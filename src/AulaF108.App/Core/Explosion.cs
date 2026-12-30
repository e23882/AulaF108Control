using System.Collections.Immutable;

namespace AulaF108.Core;

/// <summary>按住一顆鍵的期間；UpMs 為 null 表示還沒放開。</summary>
public readonly record struct KeyHold(KeySpot Key, double DownMs, double? UpMs = null);

/// <summary>
/// 「Explosion」：按住時中心亮紅光，並依上、左、下、右逐一點亮橘光；按滿三秒後，光頭沿著周圍一圈順時針旋轉，
/// 五秒後往鍵盤較遠的一側發射爆裂魔法（<see cref="Blast"/>）。提早放開就取消；開始旋轉後放開也會完成。
/// </summary>
public static class Explosion
{
    public static readonly Rgb CenterColor = new(255, 0, 0), RingColor = new(255, 110, 0);
    /// <summary>按鍵到鍵盤較遠一側的水平距離須超過這個值，才有足夠空間發射。單位為一般按鍵的寬度。</summary>
    public const double MinReach = 12;
    public const double ChargeStepMs = 500, HoldMs = 3000, HeadStepMs = 200, SpinMs = 5000;
    public const double TrailRatio = 0.6;
    const double BlastAt = HoldMs + SpinMs, BlastFrameMs = 33;

    /// <summary>Ring 從右上角開始順時針；Charge 依序為上、左、下、右。鍵盤邊緣缺少的位置會略過。</summary>
    sealed record Circle(ImmutableArray<int> Ring, ImmutableArray<int> Charge);

    const double MaxGap = 0.5; // 間隔更大就不算相鄰，例如 Esc 與 F1
    static readonly double BoardWidth = KeyLayout.Keys.Max(k => k.X + k.Width);
    static readonly ImmutableDictionary<int, Circle> Circles = KeyLayout.Keys.ToImmutableDictionary(k => k.Id, Surround);

    static readonly ImmutableDictionary<int, Blast> Blasts = KeyLayout.Keys.Where(CanCast).ToImmutableDictionary(k => k.Id, k => new Blast(k));

    public static bool CanCast(KeySpot key)
    {
        var center = key.X + key.Width / 2;
        return Math.Max(center, BoardWidth - center) > MinReach;
    }

    static Circle Surround(KeySpot key)
    {
        var (x, row) = (key.X + key.Width / 2, RowOf(key));
        // 各排左右錯開；剛好在兩鍵中間時，上排取左、下排取右，和 2-W-S-X 的直行一致
        var up = Nearest(row - 1, x, preferLeft: true);
        var down = Nearest(row + (int)key.Height, x, preferLeft: false);
        KeySpot? Side(KeySpot? from, int atRow, int direction) => from is null ? null : Beside(from, atRow, direction);
        var (left, right) = (Side(key, row, -1), Side(key, row, 1));
        KeySpot?[] ring =
        [
            Side(up, row - 1, 1), right, Side(down, row + (int)key.Height, 1), down,
            Side(down, row + (int)key.Height, -1), left, Side(up, row - 1, -1), up,
        ];
        ImmutableArray<int> Ids(IEnumerable<KeySpot?> keys) => [.. keys.OfType<KeySpot>().Select(k => k.Id).Where(id => id != key.Id).Distinct()];
        return new(Ids(ring), Ids([up, left, down, right]));
    }

    static int RowOf(KeySpot key) => (int)Math.Ceiling(key.Y - 0.25); // 功能鍵列和數字列之間多了 0.25 的空隙

    static IEnumerable<KeySpot> KeysIn(int row) => KeyLayout.Keys.Where(k => row >= RowOf(k) && row < RowOf(k) + (int)k.Height);

    static KeySpot? Nearest(int row, double x, bool preferLeft)
    {
        double Distance(KeySpot k) => Math.Max(0, Math.Max(k.X - x, x - (k.X + k.Width)));
        return KeysIn(row).Where(k => Distance(k) < MaxGap).OrderBy(Distance).ThenBy(k => preferLeft ? k.X : -k.X).FirstOrDefault();
    }

    static KeySpot? Beside(KeySpot key, int row, int direction)
    {
        double Gap(KeySpot k) => direction > 0 ? k.X - (key.X + key.Width) : key.X - (k.X + k.Width);
        return KeysIn(row).Where(k => Gap(k) is >= 0 and <= MaxGap).OrderBy(Gap).FirstOrDefault();
    }

    /// <summary>某顆鍵此刻的顏色；多個重疊時，魔法陣的中心優先，其餘取最亮的。</summary>
    public static Rgb ColorAt(KeySpot key, double nowMs, IEnumerable<KeyHold> holds)
    {
        var brightest = Rgb.Black;
        foreach (var hold in holds)
        {
            if (nowMs < hold.DownMs || nowMs >= EndOf(hold)) continue;
            var age = nowMs - hold.DownMs;
            var blast = Blasts[hold.Key.Id];
            if (hold.Key.Id == key.Id && age < BlastAt + blast.HitMs(key)) return CenterColor; // 恆亮到被爆炸波吞沒
            var color = age < BlastAt ? RingColor.Scale(LevelOf(key.Id, Circles[hold.Key.Id], age)) : blast.ColorAt(key, age - BlastAt);
            if (color.R + color.G + color.B > brightest.R + brightest.G + brightest.B) brightest = color;
        }
        return brightest;
    }

    static double LevelOf(int id, Circle circle, double age)
    {
        var charged = circle.Charge.IndexOf(id);
        if (age < HoldMs) return charged >= 0 && age >= (charged + 1) * ChargeStepMs ? 1 : 0;

        var position = circle.Ring.IndexOf(id);
        if (position < 0) return 0;
        var step = (int)((age - HoldMs) / HeadStepMs);
        // 光頭經過後每走一步降為六成；還沒經過的位置，由蓄力時的亮度開始降
        if (step >= position) return Math.Pow(TrailRatio, (step - position) % circle.Ring.Length);
        return charged >= 0 ? Math.Pow(TrailRatio, step + 1) : 0;
    }

    /// <summary>熄滅的時間：按滿三秒會完成到爆炸結束，否則放開就結束。</summary>
    public static double EndOf(KeyHold hold) =>
        hold.UpMs is { } up && up - hold.DownMs < HoldMs ? up : hold.DownMs + BlastAt + Blasts[hold.Key.Id].DurationMs;

    /// <summary>距離下一次畫面改變還有幾毫秒；沒有進行中的魔法陣時為 null。</summary>
    public static double? NextChangeMs(double nowMs, IEnumerable<KeyHold> holds) =>
        holds.Where(h => nowMs < EndOf(h)).Select(h =>
        {
            var age = nowMs - h.DownMs;
            if (age >= BlastAt) return BlastFrameMs; // 爆炸的顏色連續變化
            var (origin, step) = age < HoldMs ? (0, ChargeStepMs) : (HoldMs, HeadStepMs);
            return (double?)(origin + (Math.Floor((age - origin) / step) + 1) * step - age);
        }).Min();
}
