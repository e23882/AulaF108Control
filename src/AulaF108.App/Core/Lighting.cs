using System.Collections.Immutable;

namespace AulaF108.Core;

public enum Effect { Static, Breathing, RainbowWave, ColorCycle, Burst, Fish, Explosion }

public static class EffectKind
{
    /// <summary>鍵盤內建燈效做不到，須由本程式即時播放的燈效；不寫入鍵盤。</summary>
    public static bool IsLive(this Effect effect) => effect is Effect.Burst or Effect.Fish or Effect.Explosion;
    /// <summary>使用畫面上選的那一種顏色，不使用每顆鍵塗的顏色。</summary>
    public static bool UsesOneColor(this Effect effect) => effect is Effect.Burst or Effect.Fish;
}

public sealed record Lighting(Effect Effect, double Brightness, double Speed, ImmutableDictionary<int, Rgb> Colors)
{
    public static Lighting Default { get; } = new(Effect.Static, 1, 0.5, ImmutableDictionary<int, Rgb>.Empty);

    /// <summary>「一觸即發」與「水魚」發光的顏色，和每顆鍵塗的顏色分開。</summary>
    public Rgb BurstColor { get; init; } = new(255, 255, 255);

    public Lighting Paint(IEnumerable<KeySpot> keys, Rgb color) =>
        this with { Colors = Colors.SetItems(keys.Select(k => KeyValuePair.Create(k.Id, color))) };

    public Rgb ColorOf(KeySpot key) => Colors.GetValueOrDefault(key.Id, Rgb.Black);

    /// <summary>計算某一時間點每顆鍵的實際顏色。「一觸即發」取決於按鍵，須傳入 <paramref name="presses"/>；「水魚」須傳入 <paramref name="fish"/>；「Explosion」須傳入 <paramref name="holds"/>。</summary>
    public Rgb ColorAt(KeySpot key, double seconds, IEnumerable<KeyPress>? presses = null, FishScene? fish = null, IEnumerable<KeyHold>? holds = null)
    {
        var phase = seconds * (0.05 + Math.Clamp(Speed, 0, 1) * 0.75);
        var color = Effect switch
        {
            Effect.Breathing => ColorOf(key).Scale((1 - Math.Cos(phase * 2 * Math.PI)) / 2),
            Effect.RainbowWave => Rgb.FromHue((key.X + key.Width / 2) / 22.5 - phase),
            Effect.ColorCycle => Rgb.FromHue(phase),
            Effect.Burst => Burst.ColorAt(key, seconds * 1000, presses ?? [], BurstColor),
            Effect.Explosion => Explosion.ColorAt(key, seconds * 1000, holds ?? []),
            Effect.Fish => fish is null ? Water.ColorAt(key, seconds) : fish.ColorOf(key, BurstColor, Water.ColorAt(key, seconds)),
            _ => ColorOf(key),
        };
        return color.Scale(Brightness);
    }
}
