using AulaF108.Core;
using Xunit;

namespace AulaF108.Tests;

public class FishTests
{
    static readonly Cell Right = new(1, 0), Left = new(-1, 0), Down = new(0, 1), Up = new(0, -1);

    static string Draw(Fish fish) => string.Join("/", Enumerable.Range(0, 5).Select(y => string.Concat(Enumerable.Range(0, 7).Select(x =>
        fish.Body.Contains(new Cell(x, y)) ? '1' : fish.Glow.Contains(new Cell(x, y)) ? '0' : 'X'))));

    [Fact]
    public void Turns_head_first_with_glow_around()
    {
        var fish = new Fish(new(1, 1), Right, Down);
        Assert.Equal("X000XXX/01110XX/X000XXX/XXXXXXX/XXXXXXX", Draw(fish));
        fish = fish.BeginTurn(Down);
        Assert.Equal("XX00XXX/X0110XX/XX010XX/XXX0XXX/XXXXXXX", Draw(fish));
        fish = fish.EndTurn();
        Assert.Equal("XXX0XXX/XX010XX/XX010XX/XX010XX/XXX0XXX", Draw(fish));
        // 再轉一次就完成掉頭
        fish = fish.BeginTurn(Left);
        Assert.Equal("XXXXXXX/XXX0XXX/XX010XX/X0110XX/XX00XXX", Draw(fish));
        fish = fish.EndTurn();
        Assert.Equal("XXXXXXX/XXXXXXX/X000XXX/01110XX/X000XXX", Draw(fish));
        Assert.Equal(Left, fish.Heading);
    }

    [Theory]
    [InlineData(2, 1, "2 3 4")]
    [InlineData(18, 3, "4 5 6")]
    [InlineData(19, 0, "M2 M3 M4")]
    [InlineData(19, 5, "0 . Enter")]
    [InlineData(5, 5, "Space")]       // 空白鍵碰到就整顆亮
    public void Covers_keys(int x, int y, string keys) =>
        Assert.Equal(keys.Split(' ').Order(), KeyLayout.Keys.Where(new Fish(new(x, y), Right, Down).Covers).Select(k => k.Label).Order());

    [Fact]
    public void Every_key_can_be_reached()
    {
        var all = from x in Enumerable.Range(0, Fish.Columns - 2) from y in Enumerable.Range(0, Fish.Rows) select new Fish(new(x, y), Right, Down);
        Assert.All(KeyLayout.Keys, k => Assert.Contains(all, f => f.Covers(k)));
    }

    [Fact]
    public void Stays_inside_turns_at_walls_and_mostly_swims_slowly()
    {
        const int Tick = 10, Total = 600_000; // 每隻模擬 10 分鐘
        var (dashMs, restMs, rests, horizontal, vertical) = (0, 0, 0, 0, 0);
        var touched = new HashSet<string>();
        for (var seed = 0; seed < 20; seed++)
        {
            var tank = new FishTank(new Random(seed));
            var fish = tank.At(0, 0.5);
            var last = 0;
            for (var now = Tick; now <= Total; now += Tick)
            {
                var next = tank.At(now, 0.5);
                if (next == fish) continue;
                Assert.All(next.Body, c => Assert.True(c.X is >= 0 and < Fish.Columns && c.Y is >= 0 and < Fish.Rows));
                Assert.Equal(3, next.Body.Distinct().Count());
                // 只能直線前進一格，或經過彎曲的姿勢轉 90 度
                if (fish.Turning) Assert.Equal(fish.EndTurn(), next);
                else if (!next.Turning) Assert.Equal(fish.Swim(), next);
                else Assert.Equal((fish.Heading, 0), (next.Heading, next.Heading.X * next.Side.X + next.Heading.Y * next.Side.Y));

                var body = next.Body.ToList();
                if (body.Any(c => c.X == 0)) touched.Add("左");
                if (body.Any(c => c.X == Fish.Columns - 1)) touched.Add("右");
                if (body.Any(c => c.Y == 0)) touched.Add("上");
                if (body.Any(c => c.Y == Fish.Rows - 1)) touched.Add("下");
                if (!next.Turning && next.Heading.Y == 0) horizontal++;
                if (!next.Turning && next.Heading.X == 0) vertical++;
                var gap = now - last;
                if (gap < 250) dashMs += gap;
                else if (gap > 1000)
                {
                    Assert.InRange(gap, 2000, 5010); // 停留 2 到 5 秒
                    Assert.False(fish.Turning); // 不會停在轉彎的姿勢
                    (restMs, rests) = (restMs + gap, rests + 1);
                }
                else Assert.InRange(gap, 390, 620); // 慢游約每秒 2 格
                (fish, last) = (next, now);
            }
        }
        Assert.Equal(4, touched.Count);
        Assert.InRange(dashMs / (20.0 * Total), 0.01, 0.15);
        Assert.InRange(restMs / (20.0 * Total), 0.05, 0.3);
        Assert.InRange(20.0 * Total / rests, 8_000, 30_000); // 平均多久停一次
        Assert.True(horizontal > vertical * 3, $"水平 {horizontal}、垂直 {vertical}");
    }

    [Fact]
    public void Water_is_light_blue_and_flows_smoothly()
    {
        var levels = new List<double>();
        foreach (var key in KeyLayout.Keys)
            for (var t = 0.0; t < 30; t += 0.066)
            {
                var (now, next) = (Water.ColorAt(key, t), Water.ColorAt(key, t + 0.066));
                Assert.Equal(0, now.R);
                Assert.InRange(now.G / 170.0 - now.B / 255.0, -0.01, 0.01); // 只有明暗變化，色調不變
                Assert.InRange(Math.Abs(now.B - next.B), 0, 8); // 每格畫面的變化很小，不會閃爍
                levels.Add(now.B / 255.0);
            }
        Assert.InRange(levels.Min(), 0.03, 0.08);
        Assert.InRange(levels.Max(), 0.3, 0.36);
        Assert.True(KeyLayout.Keys.Select(k => Water.ColorAt(k, 1)).Distinct().Count() > 30); // 同一時間各鍵明暗不同，形成波浪
    }

    [Theory]
    [InlineData("4", true, true)]    // 頭
    [InlineData("3", true, false)]   // 身體
    [InlineData("2", true, false)]   // 尾巴
    [InlineData("5", false, false)]  // 光暈不算按到魚
    public void Pressing_the_head_turns_it_away(string label, bool hit, bool turns)
    {
        var key = KeyLayout.Keys.First(k => k.Label == label);
        var fish = new Fish(new(2, 1), Right, Down);
        Assert.Equal((hit, turns), (fish.Covers(key), fish.HeadAt(key)));
    }

    [Fact]
    public void Flees_fast_when_pressed_then_calms_down()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var tank = new FishTank(new Random(seed));
            var now = 0.0;
            var fish = tank.At(now, 0);
            for (var i = 0; i < seed % 50; i++) fish = tank.At(now += 3000, 0); // 先游到不同位置，包括轉彎中
            Assert.False(tank.Startle(KeyLayout.Keys.First(k => !fish.Covers(k)), now));
            Assert.Equal(fish, tank.At(now, 0));
            if (KeyLayout.Keys.Where(fish.Covers).ToList() is not { Count: > 0 } keys) continue; // 剛好在沒有按鍵的空白處
            Assert.True(tank.Startle(keys[seed % keys.Count], now));

            var moves = 0;
            for (var end = now + 1500; now < end; now += 5)
            {
                var next = tank.At(now, 0);
                if (next == fish) continue;
                Assert.All(next.Body, c => Assert.True(c.X is >= 0 and < Fish.Columns && c.Y is >= 0 and < Fish.Rows));
                if (fish.Turning) Assert.Equal(fish.EndTurn(), next);
                else if (!next.Turning) Assert.Equal(fish.Swim(), next);
                (fish, moves) = (next, moves + 1);
            }
            Assert.InRange(moves, 9, 14); // 滑桿最慢時 1.5 秒原本走不到 1 格
            Assert.False(tank.Fleeing);
        }
    }

    [Fact]
    public void Flees_immediately_while_resting()
    {
        var (tank, now) = (new FishTank(new Random(3)), 0.0);
        var fish = tank.At(now, 0.5);
        while (tank.WaitMs(now) < 1900 || !KeyLayout.Keys.Any(fish.Covers)) fish = tank.At(now += 10, 0.5);
        Assert.Equal(fish, tank.At(now + 1000, 0.5));
        Assert.True(tank.Startle(KeyLayout.Keys.First(fish.Covers), now + 1000));
        Assert.NotEqual(fish, tank.At(now + 1000, 0.5));
        Assert.True(tank.WaitMs(now + 1000) < 100);
    }

    [Fact]
    public void Speed_slider_changes_cruise_and_dash_is_faster()
    {
        Assert.True(FishTank.StepMs(1) < FishTank.StepMs(0));
        Assert.All(new[] { 0, 0.5, 1 }, s => Assert.True(FishTank.StepMs(s, dashing: true) < FishTank.StepMs(s) / 2));
    }

    [Fact]
    public void Body_is_full_and_glow_is_thirty_percent()
    {
        var light = Lighting.Default.Paint(KeyLayout.Keys, new Rgb(0, 0, 255)) with { Effect = Effect.Fish, BurstColor = new(200, 0, 0) };
        var fish = FishScene.Of(new Fish(new(5, 2), Right, Down));
        Assert.Equal(3, KeyLayout.Keys.Count(k => light.ColorAt(k, 0, null, fish).R == 200));
        Assert.Equal(8, KeyLayout.Keys.Count(k => light.ColorAt(k, 0, null, fish).R == 60));
        Assert.Equal(KeyLayout.Keys.Count - 11, KeyLayout.Keys.Count(k => light.ColorAt(k, 0, null, fish) == Water.ColorAt(k, 0)));
        Assert.Equal(8, KeyLayout.Keys.Count(k => (light with { Brightness = 0.5 }).ColorAt(k, 0, null, fish).R == 30)); // 亮度滑桿等比例調整
    }

    [Fact]
    public void Left_glow_fades_out_like_breathing()
    {
        var light = Lighting.Default with { Effect = Effect.Fish, BurstColor = new(200, 0, 0) };
        var tank = new FishTank(new Random(5));
        var before = tank.At(0, 0);
        var now = 0.0;
        Fish after;
        do after = tank.At(now += 10, 0); while (after == before);
        var left = KeyLayout.Keys.Where(k => before.LevelOf(k) > 0 && after.LevelOf(k) == 0).ToList();
        Assert.NotEmpty(left);

        int Red(KeySpot key, double age) => light.ColorAt(key, 0, null, tank.SceneAt(now + age, 0) with { Fish = after }).R;
        foreach (var key in left)
        {
            Assert.Equal(60, Red(key, 0)); // 剛離開時和光暈一樣是 30%
            var levels = Enumerable.Range(0, 16).Select(i => Red(key, i * 100)).ToList();
            Assert.Equal(levels.OrderDescending(), levels); // 只會變暗
            Assert.InRange(levels.Zip(levels.Skip(1), (a, b) => a - b).Max(), 1, 8); // 沒有突然熄滅
            Assert.InRange(levels[7], 25, 35); // 一半時間約剩一半
            Assert.Equal(0, levels[15]); // 1.5 秒後完全融回水面
        }
    }

    [Fact]
    public void Head_lights_up_gradually_in_half_a_second()
    {
        var before = FishScene.Of(new Fish(new(5, 2), Right, Down)); // 頭往前進入 O，P 成為前方的光暈
        var after = before.MoveTo(before.Fish.Swim(), 1000, FishScene.RiseMs);
        var color = new Rgb(200, 0, 0);
        int[] Reds(KeySpot key) => [.. Enumerable.Range(0, 11).Select(i => (int)(after with { NowMs = 1000 + i * 50 }).ColorOf(key, color, Rgb.Black).R)];
        var head = KeyLayout.Keys.Single(k => after.Fish.HeadAt(k));
        var front = KeyLayout.Keys.Single(k => k.Y == head.Y && k.X == head.X + 1);

        foreach (var (key, from, to) in new[] { (head, 60, 200), (front, 0, 60) })
        {
            var reds = Reds(key);
            Assert.Equal((from, to), (reds[0], reds[^1]));
            Assert.Equal(reds.Order(), reds); // 只會變亮
            Assert.InRange(reds[5], (from + to) / 2 - 2, (from + to) / 2 + 2);
            Assert.True(reds.Zip(reds.Skip(1), (a, b) => b - a).Max() < (to - from) * 0.2); // 沒有突然點亮
        }
    }

    [Fact]
    public void Colors_never_jump_while_swimming()
    {
        var light = Lighting.Default with { Effect = Effect.Fish, BurstColor = new(200, 0, 0) };
        var tank = new FishTank(new Random(11));
        var previous = KeyLayout.Keys.ToDictionary(k => k.Id, _ => -1);
        for (var now = 0; now < 120_000; now += 10)
        {
            var scene = tank.SceneAt(now, 0.5);
            foreach (var key in KeyLayout.Keys)
            {
                var red = (int)light.ColorAt(key, now / 1000.0, null, scene).R;
                if (previous[key.Id] >= 0) Assert.InRange(Math.Abs(red - previous[key.Id]), 0, 20); // 10 毫秒內的變化
                previous[key.Id] = red;
            }
        }
    }

    [Fact]
    public void Fleeing_leaves_no_trail()
    {
        var before = FishScene.Of(new Fish(new(5, 2), Right, Down));
        var next = before.Fish.Swim();
        var fleeing = before.MoveTo(next, 1000, 140, cutTail: true);
        Assert.Equal(next.Body.Concat(next.Glow).ToHashSet(), fleeing.Lights.Keys.ToHashSet()); // 離開的格子立刻恢復成水面
        Assert.Equal(Fish.GlowLevel, fleeing.Lights[before.Fish.Tail].LevelAt(1000), 6); // 尾巴立刻降為光暈
        Assert.True(before.MoveTo(next, 1000, 500).Lights.Count > fleeing.Lights.Count); // 平常仍有拖尾

        var tank = new FishTank(new Random(2));
        var (now, fish) = (0.0, tank.At(0, 0.5));
        while (!KeyLayout.Keys.Any(fish.Covers)) fish = tank.At(now += 10, 0.5);
        tank.Startle(KeyLayout.Keys.First(fish.Covers), now);
        now += 2000; // 按下前留下的光暈已經消失
        for (; tank.Fleeing; now += 5)
        {
            var scene = tank.SceneAt(now, 0.5);
            if (!tank.Fleeing) break;
            Assert.Equal(scene.Fish.Body.Concat(scene.Fish.Glow).ToHashSet(), scene.Lights.Where(l => !l.Value.IsDark(now)).Select(l => l.Key).ToHashSet());
        }
    }

    [Fact]
    public void Fish_stays_visible_while_fleeing()
    {
        var tank = new FishTank(new Random(2));
        var (now, fish) = (0.0, tank.At(0, 0.5));
        while (!KeyLayout.Keys.Any(fish.Covers)) fish = tank.At(now += 10, 0.5);
        tank.Startle(KeyLayout.Keys.First(fish.Covers), now);
        while (tank.Fleeing)
        {
            var scene = tank.SceneAt(now += 5, 0.5);
            Assert.True(scene.Fish.Body.Max(c => scene.Lights[c].LevelAt(now)) > 0.7);
        }
    }
}
