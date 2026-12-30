using AulaF108.Core;
using Xunit;

namespace AulaF108.Tests;

public class ExplosionTests
{
    static readonly Lighting Light = Lighting.Default with { Effect = Effect.Explosion };
    static KeySpot Key(string label) => KeyLayout.Keys.First(k => k.Label == label);

    static string Lit(double ms, KeyHold hold, Rgb color) => string.Join(" ", KeyLayout.Keys
        .Where(k => Explosion.ColorAt(k, ms, [hold]) == color).Select(k => k.Label).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData(0, "")]
    [InlineData(499, "")]
    [InlineData(500, "2")]
    [InlineData(1000, "2 Q")]
    [InlineData(1500, "2 Q S")]
    [InlineData(2000, "2 E Q S")]
    [InlineData(2999, "2 E Q S")]
    public void Charges_up_left_down_right(double ms, string orange)
    {
        var hold = new KeyHold(Key("W"), 0);
        Assert.Equal(("W", orange), (Lit(ms, hold, Explosion.CenterColor), Lit(ms, hold, Explosion.RingColor)));
    }

    [Fact]
    public void Head_circles_clockwise_every_200ms_for_five_seconds()
    {
        var hold = new KeyHold(Key("W"), 0);
        string[] order = ["3", "E", "D", "S", "A", "Q", "1", "2"];
        for (var step = 0; step < 25; step++)
            foreach (var ms in new[] { 3000 + step * 200, 3199 + step * 200 })
            {
                Assert.Equal((order[step % 8], "W"), (Lit(ms, hold, Explosion.RingColor), Lit(ms, hold, Explosion.CenterColor)));
                if (step == 0) continue;
                Assert.Equal(Explosion.RingColor.Scale(0.6), Explosion.ColorAt(Key(order[(step - 1) % 8]), ms, [hold]));
                if (step > 1) Assert.Equal(Explosion.RingColor.Scale(0.36), Explosion.ColorAt(Key(order[(step - 2) % 8]), ms, [hold]));
            }
    }

    [Theory]
    [InlineData(2999, true)]   // 未滿三秒：放開就取消
    [InlineData(3000, false)]  // 已開始旋轉：完成到爆炸結束
    public void Releasing_early_cancels(double up, bool cancelled) =>
        Assert.Equal(cancelled ? up : Explosion.EndOf(new(Key("W"), 0)), Explosion.EndOf(new(Key("W"), 0, up)));

    [Theory]
    [InlineData("W", 22)]      // 從最右邊炸開
    [InlineData("5", 22)]
    [InlineData("PgUp", 0.5)]  // 從最左邊炸開
    [InlineData("Num", 0.5)]
    public void Blast_starts_on_the_far_side_and_covers_the_board(string caster, double targetX)
    {
        var hold = new KeyHold(Key(caster), 0);
        var end = Explosion.EndOf(hold);
        Assert.InRange(end, 10_000, 11_500);
        double FirstWhite(KeySpot key) => Enumerable.Range(0, (int)(end - 8000)).Select(i => 8000.0 + i)
            .First(ms => Explosion.ColorAt(key, ms, [hold]) is { R: > 250, G: > 245, B: > 200 });
        var hits = KeyLayout.Keys.ToDictionary(k => k.Id, FirstWhite); // 每顆鍵都會被爆炸波掃到
        var first = KeyLayout.Keys.MinBy(k => hits[k.Id])!;
        Assert.InRange(first.X + first.Width / 2, targetX - 1.5, targetX + 1.5);
        Assert.InRange(hits[first.Id], 8400, 8500); // 光束 0.4 秒後落地

        // 被掃到後只會變暗，不會再閃
        foreach (var key in KeyLayout.Keys)
        {
            var light = Enumerable.Range(0, 60).Select(i => Explosion.ColorAt(key, hits[key.Id] + i * 33, [hold])).Select(c => c.R + c.G + c.B).ToList();
            Assert.Equal(light.OrderDescending(), light);
            Assert.Equal(Rgb.Black, Explosion.ColorAt(key, end, [hold]));
        }
    }

    [Fact]
    public void Blast_goes_left_when_cast_from_the_right()
    {
        var hold = new KeyHold(Key("PgUp"), 0);
        Assert.NotEqual(Rgb.Black, Explosion.ColorAt(Key("Caps"), 8500, [hold]));
        Assert.Equal(Rgb.Black, Explosion.ColorAt(Key("*"), 8500, [hold]));
    }

    [Theory]
    [InlineData("W", true)]
    [InlineData("Esc", true)]
    [InlineData("H", true)]
    [InlineData("P", false)]
    [InlineData("[", false)]  // 剛好 12，不算超過
    public void Needs_reach_over_twelve(string label, bool ok) => Assert.Equal(ok, Explosion.CanCast(Key(label)));

    [Theory]
    [InlineData("G", "B F H T")]
    [InlineData("Esc", "`")]
    [InlineData("5", "4 6 F4 T")]
    [InlineData("↑", "↓")]
    public void Neighbours_follow_the_physical_layout(string center, string expected) =>
        Assert.Equal(expected, Lit(2999, new(Key(center), 0), Explosion.RingColor));

    [Fact]
    public void Every_spell_plays_without_error() => Assert.All(KeyLayout.Keys.Where(Explosion.CanCast), center =>
    {
        for (var ms = 0; ms <= 11_500; ms += 100)
            foreach (var key in KeyLayout.Keys) Explosion.ColorAt(key, ms, [new(center, 0)]);
        Assert.NotEqual("", Lit(3000, new(center, 0), Explosion.RingColor));
    });

    [Fact]
    public void Next_change_and_brightness()
    {
        KeyHold[] hold = [new(Key("W"), 100)];
        Assert.Equal([500, 1, 200, 50, 33, null], new double[] { 100, 3099, 3100, 3250, 8100, 11_600 }.Select(t => Explosion.NextChangeMs(t, hold)));
        Assert.Equal(new Rgb(128, 0, 0), (Light with { Brightness = 0.5 }).ColorAt(Key("W"), 0.2, holds: hold));
    }

    [Fact]
    public void Log_tracks_press_and_release()
    {
        var log = new PressLog();
        log.Hold(Key("P"), true); // 距離不夠，沒有反應
        Assert.Empty(log.Holds);
        log.Hold(Key("W"), true);
        Assert.Null(Assert.Single(log.Holds).UpMs);
        log.Hold(Key("W"), false);
        Assert.NotNull(Assert.Single(log.Holds).UpMs);
        log.Hold(Key("E"), true);
        Assert.Equal("E", Assert.Single(log.Holds).Key.Label); // 已取消的不再保留
        log.Clear();
        Assert.Empty(log.Holds);
    }
}
