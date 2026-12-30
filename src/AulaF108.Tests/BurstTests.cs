using System.IO;
using AulaF108.Core;
using AulaF108.Hardware;
using Xunit;

namespace AulaF108.Tests;

public class BurstTests
{
    static KeySpot Key(string label) => KeyLayout.Keys.First(k => k.Label == label);
    static readonly Lighting Red = Lighting.Default.Paint(KeyLayout.Keys, new Rgb(0, 0, 255)) with { Effect = Effect.Burst, BurstColor = new(255, 0, 0) };
    static string Lit(string pressed, double ms, int red) => string.Join(" ", KeyLayout.Keys
        .Where(k => Red.ColorAt(k, ms / 1000, [new(Key(pressed), 0)]).R == red).Select(k => k.Label).Order(StringComparer.Ordinal));

    [Fact]
    public void Is_dark_until_a_key_is_pressed() =>
        Assert.All(KeyLayout.Keys, k => Assert.Equal(Rgb.Black, Red.ColorAt(k, 1)));

    [Theory]
    [InlineData(0, "G", "", "")]
    [InlineData(9, "G", "", "")]
    [InlineData(10, "G", "B F H T", "")]
    [InlineData(49, "G", "B F H T", "")]
    [InlineData(50, "G", "B F H T", "6 D J Space")]
    [InlineData(149, "G", "B F H T", "6 D J Space")]
    [InlineData(150, "G", "B F H T", "")]
    [InlineData(209, "G", "B F H T", "")]
    [InlineData(210, "", "", "")]
    public void Spreads_on_schedule(double ms, string center, string one, string two) =>
        Assert.Equal((center, one, two), (Lit("G", ms, 255), Lit("G", ms, 153), Lit("G", ms, 51)));

    [Theory]
    [InlineData("Esc", "`", "F1 Tab")]          // 和 F1 之間空一格
    [InlineData("F4", "5 F3 F5", "F2 F6 T")]    // 和 F5 之間空半格
    public void Handles_edges_and_gaps(string pressed, string one, string two) =>
        Assert.Equal((one, two), (Lit(pressed, 60, 153), Lit(pressed, 60, 51)));

    [Fact]
    public void Overlap_keeps_brightest_and_brightness_applies()
    {
        KeyPress[] both = [new(Key("G"), 0), new(Key("H"), 0)];
        Assert.Equal(255, Red.ColorAt(Key("H"), 0.06, both).R);
        Assert.Equal(128, (Red with { Brightness = 0.5 }).ColorAt(Key("G"), 0, both).R);
    }

    [Fact]
    public void Next_change_follows_schedule()
    {
        KeyPress[] one = [new(Key("G"), 100)];
        Assert.Equal([10, 40, 100, 60, null], new double[] { 100, 110, 150, 250, 310 }.Select(t => Burst.NextChangeMs(t, one)));
    }

    [Fact]
    public void Scan_codes_match_measured_map()
    {
        foreach (var p in File.ReadAllLines("led-map.csv").Skip(1).Select(l => l.Split(',', 3)).Where(p => p[1] is not ("-1" or "256" or "69" or "325")))
            Assert.Equal(int.Parse(p[0]), KeyScan.Find(int.Parse(p[1]) & 0xFF, int.Parse(p[1]) > 255, false, 0)!.Id);
        Assert.Equal("Pause", KeyScan.Find(0x1D, false, true, 0x13)!.Label);
        Assert.Equal("Num", KeyScan.Find(0x45, false, false, 0x90)!.Label);
        Assert.Null(KeyScan.Find(0x2A, true, false, 0xFF));
        Assert.Equal("M4", KeyScan.FindMedia(0xE9)!.Label);
        Assert.Null(KeyScan.FindMedia(0));
    }

    // 只登記與取消，不讀取任何按鍵
    [Fact]
    public void Watcher_registers_and_releases()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { for (var i = 0; i < 2; i++) new KeyWatcher((_, _) => { }).Dispose(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }
}
