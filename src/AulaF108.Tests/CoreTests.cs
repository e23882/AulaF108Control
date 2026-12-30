using System.IO;
using AulaF108.Core;
using Xunit;

namespace AulaF108.Tests;

public class CoreTests
{
    static KeySpot Key(int id) => KeyLayout.Keys.Single(k => k.Id == id);

    [Fact]
    public void Layout_has_108_keys_with_unique_leds_and_no_overlap()
    {
        var keys = KeyLayout.Keys;
        Assert.Equal(108, keys.Count);
        var leds = keys.SelectMany(k => k.Leds).ToList();
        Assert.Equal(leds.Count, leds.Distinct().Count());
        Assert.All(leds, l => Assert.InRange(l, 0, Protocol.LedCount - 1));
        foreach (var a in keys)
            foreach (var b in keys.Where(b => b.Id > a.Id))
                Assert.False(a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height,
                    $"{a.Label}/{b.Label}");
    }

    [Fact]
    public void Layout_matches_measured_map()
    {
        var alias = new Dictionary<string, string>
        {
            ["Caps Lock"] = "Caps", ["Left Windows"] = "Win", ["Right Alt"] = "Alt", ["Application"] = "Menu",
            ["Right Shift"] = "Shift", ["Right Ctrl"] = "Ctrl", ["Backspace"] = "Back", ["Prnt Scrn"] = "PrtSc",
            ["Insert"] = "Ins", ["Delete"] = "Del", ["Left"] = "←", ["Up"] = "↑", ["Down"] = "↓", ["Right"] = "→",
            ["Scroll Lock"] = "ScrLk", ["Page Up"] = "PgUp", ["Page Down"] = "PgDn", ["Num Lock"] = "Num",
            ["Num Del"] = ".", ["scan 256"] = "M1",
        };
        var measured = File.ReadAllLines("led-map.csv").Skip(1).Select(l => l.Split(',', 3))
            .Where(p => p[1] != "-1").ToDictionary(p => int.Parse(p[0]), p => p[2][1..^1].Replace("\"\"", "\""));
        Assert.Equal(104, measured.Count);
        foreach (var (led, name) in measured)
            Assert.Equal(alias.GetValueOrDefault(name) ?? (name.StartsWith("Num ") ? name[4..] : name), Key(led).Label);
        Assert.Equal([59, 108, 114, 120], KeyLayout.Keys.Select(k => k.Id).Except(measured.Keys).Order());
    }

    [Fact]
    public void Frame_matches_verified_esc_red_packet()
    {
        var expected = new byte[520];
        expected[0] = 6; expected[1] = 8; expected[4] = 1; expected[6] = 0x7A; expected[7] = 1; expected[8] = 255;
        Assert.Equal(expected, Protocol.Frame(k => k.Id == 0 ? new Rgb(255, 0, 0) : Rgb.Black));
    }

    [Fact]
    public void Frame_writes_every_led_of_a_key()
    {
        var p = Protocol.Frame(k => k.Label == "Fn" ? new Rgb(1, 2, 3) : Rgb.Black);
        Assert.Equal([1, 2, 3], p[(8 + 59 * 3)..(11 + 59 * 3)]);
        Assert.Equal([1, 2, 3], p[(8 + 71 * 3)..(11 + 71 * 3)]);
    }

    [Fact]
    public void Model_check_accepts_only_expected_reply()
    {
        var reply = Protocol.ReplyBuffer();
        Assert.False(Protocol.IsExpectedModel(reply));
        reply[1] = 0x82; reply[13] = 0xBA;
        Assert.True(Protocol.IsExpectedModel(reply));
        reply[13] = 0xB9;
        Assert.False(Protocol.IsExpectedModel(reply));
    }

    [Theory]
    [InlineData("#FF8000", true)]
    [InlineData("ff8000", true)]
    [InlineData("#FFF", false)]
    [InlineData("+12345", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Parses_hex(string? text, bool ok)
    {
        Assert.Equal(ok, Rgb.TryParse(text, out var c));
        if (ok) Assert.Equal(new Rgb(255, 128, 0), c);
    }

    [Fact]
    public void Hue_hits_primaries_and_wraps()
    {
        Assert.Equal(new Rgb(255, 0, 0), Rgb.FromHue(0));
        Assert.Equal(new Rgb(0, 255, 0), Rgb.FromHue(1 / 3.0));
        Assert.Equal(new Rgb(0, 0, 255), Rgb.FromHue(2 / 3.0));
        Assert.Equal(new Rgb(255, 0, 0), Rgb.FromHue(-1));
    }

    [Fact]
    public void Paint_returns_new_value_and_effects_apply()
    {
        var red = new Rgb(255, 0, 0);
        var painted = Lighting.Default.Paint([Key(0)], red);
        Assert.Empty(Lighting.Default.Colors);
        Assert.Equal(red, painted.ColorAt(Key(0), 9));
        Assert.Equal(new Rgb(128, 0, 0), (painted with { Brightness = 0.5 }).ColorAt(Key(0), 0));
        Assert.Equal(Rgb.Black, (painted with { Effect = Effect.Breathing }).ColorAt(Key(0), 0));
        var wave = painted with { Effect = Effect.RainbowWave };
        Assert.NotEqual(wave.ColorAt(Key(0), 0), wave.ColorAt(Key(75), 0));
        var cycle = painted with { Effect = Effect.ColorCycle };
        Assert.Equal(cycle.ColorAt(Key(0), 1), cycle.ColorAt(Key(75), 1));
        Assert.NotEqual(cycle.ColorAt(Key(0), 0), cycle.ColorAt(Key(0), 1));
    }

    [Fact]
    public void Profiles_round_trip_and_reject_bad_input()
    {
        var dir = Directory.CreateTempSubdirectory("aula-test-").FullName;
        try
        {
            var store = new ProfileStore(dir);
            var saved = (Lighting.Default with { Effect = Effect.Breathing, Speed = 0.3, BurstColor = new(4, 5, 6) }).Paint([Key(0)], new Rgb(1, 2, 3));
            store.Save("工作", saved);
            Assert.Equal(["工作"], store.Names());
            var loaded = store.Load("工作");
            Assert.Equal(Effect.Breathing, loaded.Effect);
            Assert.Equal((0.3, new Rgb(4, 5, 6)), (loaded.Speed, loaded.BurstColor));
            File.WriteAllText(Path.Combine(dir, "舊.json"), """{"Effect":"Static","Brightness":1,"Speed":1,"Colors":{}}""");
            Assert.Equal(new Rgb(255, 255, 255), store.Load("舊").BurstColor);
            File.Delete(Path.Combine(dir, "舊.json"));
            Assert.Equal(saved.Colors.ToList(), loaded.Colors.ToList());
            Assert.Throws<ArgumentException>(() => store.Save("../x", saved));
            Assert.Throws<ArgumentException>(() => store.Save(" ", saved));
            File.WriteAllText(Path.Combine(dir, "壞.json"), "{oops");
            Assert.Throws<InvalidDataException>(() => store.Load("壞"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
