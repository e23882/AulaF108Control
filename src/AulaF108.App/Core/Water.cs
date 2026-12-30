namespace AulaF108.Core;

/// <summary>「水魚」的背景：水藍色的波浪，由兩道方向與速度不同的波疊加，看起來不會規律重複。</summary>
public static class Water
{
    public static readonly Rgb Color = new(0, 170, 255);
    /// <summary>亮度範圍；最亮也遠低於魚本身，讓魚保持清楚。</summary>
    public const double MinLevel = 0.04, MaxLevel = 0.35;

    // 波長的單位為一般按鍵的寬度；Weight 合計為 1
    readonly record struct Wave(double LengthX, double LengthY, double PeriodSeconds, double Weight);
    static readonly Wave[] Waves = [new(9, 14, 4, 0.65), new(-6, 8, 6.5, 0.35)];

    public static Rgb ColorAt(KeySpot key, double seconds)
    {
        var (x, y) = (key.X + key.Width / 2, key.Y + key.Height / 2);
        var height = Waves.Sum(w => w.Weight * Math.Sin(2 * Math.PI * (x / w.LengthX + y / w.LengthY - seconds / w.PeriodSeconds)));
        return Color.Scale(MinLevel + (MaxLevel - MinLevel) * (height + 1) / 2);
    }
}
