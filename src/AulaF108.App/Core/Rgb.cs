using System.Globalization;

namespace AulaF108.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Black = new(0, 0, 0);

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public static bool TryParse(string? text, out Rgb color)
    {
        color = Black;
        var hex = text?.Trim().TrimStart('#');
        if (hex?.Length != 6 || !hex.All(char.IsAsciiHexDigit)) return false;
        var v = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        color = new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public Rgb Scale(double factor)
    {
        var f = Math.Clamp(factor, 0, 1);
        return new Rgb((byte)Math.Round(R * f), (byte)Math.Round(G * f), (byte)Math.Round(B * f));
    }

    /// <summary>往 <paramref name="other"/> 混合；0 為原色，1 為對方的顏色。</summary>
    public Rgb Mix(Rgb other, double amount)
    {
        var f = Math.Clamp(amount, 0, 1);
        byte Blend(byte from, byte to) => (byte)Math.Round(from + (to - from) * f);
        return new Rgb(Blend(R, other.R), Blend(G, other.G), Blend(B, other.B));
    }

    /// <summary>飽和度與亮度全滿的色相，hue 以 1 為一圈。</summary>
    public static Rgb FromHue(double hue)
    {
        var h = (hue - Math.Floor(hue)) * 6;
        byte Channel(double offset)
        {
            var k = (offset + h) % 6;
            return (byte)Math.Round(255 * (1 - Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return new Rgb(Channel(5), Channel(3), Channel(1));
    }
}
