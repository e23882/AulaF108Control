using System.IO;
using AulaF108.Core;

namespace AulaF108.Onboard;

/// <summary>
/// 把本程式的燈效對應到鍵盤內建的燈效，由鍵盤自己執行，不需要開著程式。
/// 只改燈光設定區裡的燈效編號，以及該燈效的亮度、速度與顏色；其餘位元組保留原值。
/// </summary>
public static class BuiltInEffect
{
    public const int CustomFlag = 0x09, EffectId = 0x0A;
    /// <summary>每個燈效 2 bytes：亮度，接著是速度（高 4 bits）與顏色（低 4 bits）。</summary>
    const int Slots = 0x3A;
    const int MaxLevel = 4, Colorful = 7;
    /// <summary>亮度的最高位元是流動方向，不屬於亮度，必須保留。</summary>
    const int DirectionBit = 0x80;

    static readonly (Effect Effect, byte Id)[] Ids = [(Effect.Breathing, 2), (Effect.ColorCycle, 3), (Effect.RainbowWave, 11)];

    /// <summary>鍵盤內建的顏色，順序就是編號。</summary>
    static readonly Rgb[] Palette =
        [new(255, 0, 0), new(0, 255, 0), new(0, 0, 255), new(255, 255, 0), new(255, 0, 255), new(0, 255, 255), new(255, 255, 255)];

    public static Effect? EffectOf(byte[] config) =>
        Ids.Where(x => x.Id == config[EffectId]).Select(x => (Effect?)x.Effect).FirstOrDefault();

    public static byte[] Encode(byte[] config, Lighting lighting)
    {
        var id = Ids.Single(x => x.Effect == lighting.Effect).Id;
        var slot = SlotOf(id);
        var color = lighting.Effect == Effect.Breathing ? NearestColor(lighting) : Colorful;
        var next = config.ToArray();
        (next[CustomFlag], next[EffectId]) = (0, id);
        next[slot] = (byte)(config[slot] & DirectionBit | Level(lighting.Brightness));
        next[slot + 1] = (byte)(Level(lighting.Speed) << 4 | color);
        return next;
    }

    /// <summary>由鍵盤的設定還原亮度、速度與呼吸的顏色；其他燈效的按鍵顏色沿用 <paramref name="painted"/>。</summary>
    public static Lighting Decode(byte[] config, Effect effect, Lighting painted)
    {
        var slot = SlotOf(config[EffectId]);
        var color = config[slot + 1] & 0x0F;
        var colored = effect == Effect.Breathing && color < Palette.Length ? painted.Paint(KeyLayout.Keys, Palette[color]) : painted;
        return colored with
        {
            Effect = effect,
            Brightness = Fraction(config[slot] & ~DirectionBit),
            Speed = Fraction(config[slot + 1] >> 4),
        };
    }

    static int SlotOf(int id) => Slots + 2 * (id - 1);
    static int Level(double fraction) => (int)Math.Round(Math.Clamp(fraction, 0, 1) * MaxLevel, MidpointRounding.AwayFromZero);
    static double Fraction(int level) => Math.Min(level, MaxLevel) / (double)MaxLevel;

    // 內建的呼吸只有一種顏色：取最多按鍵使用的顏色，再找最接近的內建色
    static int NearestColor(Lighting lighting)
    {
        var main = KeyLayout.Keys.Select(lighting.ColorOf).Where(c => c != Rgb.Black).GroupBy(c => c).MaxBy(g => g.Count())?.Key
            ?? throw new InvalidDataException("所有按鍵都是黑色，請先塗上呼吸要用的顏色。");
        var scale = 255.0 / Math.Max(main.R, Math.Max(main.G, main.B)); // 只比較色調，明暗由亮度決定
        double Distance(Rgb c) => Math.Pow(main.R * scale - c.R, 2) + Math.Pow(main.G * scale - c.G, 2) + Math.Pow(main.B * scale - c.B, 2);
        return Array.IndexOf(Palette, Palette.MinBy(Distance));
    }
}
