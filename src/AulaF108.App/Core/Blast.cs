namespace AulaF108.Core;

/// <summary>
/// 「Explosion」的結尾：光束從施法的按鍵射向鍵盤最遠的邊緣，在那裡炸開，火焰擴散到整把鍵盤後慢慢熄滅。
/// 每顆鍵只會亮一次，不會反覆閃爍。
/// </summary>
public sealed class Blast
{
    public const double BeamMs = 400;
    const double WaveSpeed = 0.02; // 每毫秒擴散的距離
    const double BeamHalfWidth = 0.6, BeamTailMs = 250;
    const double EdgeInset = 0.5, MiddleY = 3.125; // 落點在最邊緣一行按鍵的中央

    /// <summary>火焰的顏色變化；時間從爆炸波到達該鍵算起。</summary>
    static readonly (double Ms, Rgb Color)[] Flame =
        [(0, new(255, 255, 255)), (150, new(255, 220, 60)), (450, new(255, 110, 0)), (950, new(180, 10, 0)), (1700, Rgb.Black)];

    static readonly double BoardWidth = KeyLayout.Keys.Max(k => k.X + k.Width);
    readonly (double X, double Y) from, target;

    public Blast(KeySpot caster)
    {
        from = CenterOf(caster);
        target = (BoardWidth - from.X >= from.X ? BoardWidth - EdgeInset : EdgeInset, MiddleY);
        DurationMs = BeamMs + KeyLayout.Keys.Max(k => DistanceTo(CenterOf(k))) / WaveSpeed + Flame[^1].Ms;
    }

    public double DurationMs { get; }

    /// <summary>爆炸波到達這顆鍵的時間。</summary>
    public double HitMs(KeySpot key) => BeamMs + DistanceTo(CenterOf(key)) / WaveSpeed;

    public Rgb ColorAt(KeySpot key, double ms)
    {
        var burning = ms - HitMs(key);
        return burning >= 0 ? FlameAt(burning) : BeamAt(CenterOf(key), ms);
    }

    static Rgb FlameAt(double ms)
    {
        for (var i = 1; i < Flame.Length; i++)
            if (ms < Flame[i].Ms)
                return Flame[i - 1].Color.Mix(Flame[i].Color, (ms - Flame[i - 1].Ms) / (Flame[i].Ms - Flame[i - 1].Ms));
        return Rgb.Black;
    }

    // 光束的前端由施法處移到落點，經過後迅速變暗
    Rgb BeamAt((double X, double Y) key, double ms)
    {
        var (dx, dy) = (target.X - from.X, target.Y - from.Y);
        var along = ((key.X - from.X) * dx + (key.Y - from.Y) * dy) / (dx * dx + dy * dy);
        if (along is < 0 or > 1) return Rgb.Black;
        var aside = Math.Sqrt(Math.Pow(key.X - from.X - along * dx, 2) + Math.Pow(key.Y - from.Y - along * dy, 2));
        var age = ms - along * BeamMs;
        if (aside > BeamHalfWidth || age < 0 || age >= BeamTailMs) return Rgb.Black;
        return Flame[1].Color.Scale(1 - age / BeamTailMs);
    }

    double DistanceTo((double X, double Y) point) => Math.Sqrt(Math.Pow(point.X - target.X, 2) + Math.Pow(point.Y - target.Y, 2));
    static (double X, double Y) CenterOf(KeySpot key) => (key.X + key.Width / 2, key.Y + key.Height / 2);
}
