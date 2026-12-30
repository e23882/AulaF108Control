using System.Collections.Immutable;

namespace AulaF108.Core;

public enum Effect { Static, Breathing, RainbowWave, ColorCycle }

public sealed record Lighting(Effect Effect, double Brightness, double Speed, ImmutableDictionary<int, Rgb> Colors)
{
    public static Lighting Default { get; } = new(Effect.Static, 1, 0.5, ImmutableDictionary<int, Rgb>.Empty);

    public Lighting Paint(IEnumerable<KeySpot> keys, Rgb color) =>
        this with { Colors = Colors.SetItems(keys.Select(k => KeyValuePair.Create(k.Id, color))) };

    public Rgb ColorOf(KeySpot key) => Colors.GetValueOrDefault(key.Id, Rgb.Black);

    /// <summary>計算某一時間點每顆鍵的實際顏色。</summary>
    public Rgb ColorAt(KeySpot key, double seconds)
    {
        var phase = seconds * (0.05 + Math.Clamp(Speed, 0, 1) * 0.75);
        var color = Effect switch
        {
            Effect.Breathing => ColorOf(key).Scale((1 - Math.Cos(phase * 2 * Math.PI)) / 2),
            Effect.RainbowWave => Rgb.FromHue((key.X + key.Width / 2) / 22.5 - phase),
            Effect.ColorCycle => Rgb.FromHue(phase),
            _ => ColorOf(key),
        };
        return color.Scale(Brightness);
    }
}
