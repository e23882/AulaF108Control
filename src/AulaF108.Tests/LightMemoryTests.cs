using System.IO;
using AulaF108.Core;
using AulaF108.Hardware;
using AulaF108.Onboard;
using Xunit;

namespace AulaF108.Tests;

// 全部使用模擬鍵盤，不會碰到真實硬體
public sealed class LightMemoryTests : IDisposable
{
    sealed class NoVendor : IVendorDriver
    {
        public bool Pause() => false;
        public void Resume() => throw new InvalidOperationException("沒有暫停就不該恢復");
    }

    internal sealed class FakeLights : IConfigTransport
    {
        // 取自實機備份的燈光設定（不含個人資料）
        public readonly byte[] Config = Convert.FromHexString(
            "00030301000004040700012001000000" + "00000100030100FF0400000003000301" + "00000000000000000000000000000000" + "0000000000000000FFFF044004400447" +
            "04470447044704470447044704470447" + "04470447044704470447044704470447" + "04370747074707440744074407440744" + "07440744040404040404040404045AA5");
        public readonly byte[] Colors = [.. Enumerable.Repeat((byte)7, 378)];
        public readonly List<int> Writes = [];
        public Action<int>? AfterWrite;
        byte[] reply = [];

        public void Send(byte[] p)
        {
            var block = (p[1] & 0x7F) switch { 4 => Config, 6 => Colors, _ => throw new InvalidOperationException("不允許的指令") };
            Assert.Equal((520, 6, 0, 0, 1, 0, block.Length), (p.Length, p[0], p[2], p[3], p[4], p[5], p[6] | p[7] << 8));
            if (p[1] >= 0x80) { reply = p.ToArray(); block.CopyTo(reply, 8); return; }
            p.AsSpan(8, block.Length).CopyTo(block);
            Writes.Add(p[1]);
            AfterWrite?.Invoke(p[1]);
        }
        public byte[] Receive() => reply;
        public void Dispose() { }
    }

    readonly string root = Directory.CreateTempSubdirectory("aula-light-").FullName;
    readonly FakeLights lights = new();
    LightMemory Memory => new(() => lights, new NoVendor(), Path.Combine(root, "backup"), new ProfileStore(Path.Combine(root, "state")), 0);
    static readonly Lighting Orange = Lighting.Default.Paint(KeyLayout.Keys, new Rgb(255, 122, 1));

    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public async Task Stores_planar_colors_and_changes_only_two_config_bytes()
    {
        var before = lights.Config.ToArray();
        await Memory.SaveAsync(Orange);
        Assert.Equal((255, 122, 1), (lights.Colors[35], lights.Colors[126 + 35], lights.Colors[252 + 35]));
        Assert.Equal([9, 10], Enumerable.Range(0, 128).Where(i => before[i] != lights.Config[i]));
        Assert.Equal((1, 21), (lights.Config[9], lights.Config[10]));
        var unused = Enumerable.Range(0, 126).Except(KeyLayout.Keys.SelectMany(k => k.Leds));
        Assert.All(unused, led => Assert.Equal(7, lights.Colors[led]));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(Directory.GetDirectories(Path.Combine(root, "backup")).Single(), "led.bin")));
    }

    [Fact]
    public async Task Applying_the_same_colors_again_does_not_write()
    {
        await Memory.SaveAsync(Orange);
        await Memory.SaveAsync(Orange);
        Assert.Equal([4, 6], lights.Writes);
    }

    [Fact]
    public async Task Rolls_back_when_verification_fails()
    {
        var (config, colors, broken) = (lights.Config.ToArray(), lights.Colors.ToArray(), false);
        lights.AfterWrite = block => { if (block == 6 && !broken) { broken = true; lights.Colors[0] ^= 1; } };
        Assert.Contains("已自動復原", (await Assert.ThrowsAsync<IOException>(() => Memory.SaveAsync(Orange))).Message);
        Assert.Equal(config, lights.Config);
        Assert.Equal(colors, lights.Colors);
    }

    [Fact]
    public async Task Refuses_unknown_config_format()
    {
        lights.Config[0x7F] = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => Memory.SaveAsync(Orange));
        Assert.Empty(lights.Writes);
    }

    [Fact]
    public async Task Reads_back_original_colors_and_brightness()
    {
        var dim = Orange with { Brightness = 0.4 };
        await Memory.SaveAsync(dim);
        var read = (await Memory.ReadAsync())!;
        Assert.Equal(0.4, read.Brightness);
        Assert.All(KeyLayout.Keys, k => Assert.Equal(dim.ColorOf(k), read.ColorOf(k)));
    }

    [Fact]
    public async Task Uses_keyboard_colors_when_changed_elsewhere()
    {
        await Memory.SaveAsync(Orange with { Brightness = 0.4 });
        lights.Colors[0] = 200; // Esc 的紅色
        var read = (await Memory.ReadAsync())!;
        Assert.Equal((1.0, new Rgb(200, 49, 0)), (read.Brightness, read.ColorOf(KeyLayout.Keys[0])));
    }

    [Fact]
    public async Task Built_in_effect_has_no_key_colors_and_reading_never_writes()
    {
        Assert.Null(await Memory.ReadAsync());
        Assert.Empty(lights.Writes);
    }

    [Theory]
    [InlineData(Effect.Breathing, 2, 0x3C, 0x30)]    // 橘色最接近內建的紅色 0
    [InlineData(Effect.ColorCycle, 3, 0x3E, 0x37)]
    [InlineData(Effect.RainbowWave, 11, 0x4E, 0x37)]
    public async Task Stores_animated_effects_as_built_in_effects(Effect effect, int id, int slot, int speedAndColor)
    {
        await Memory.SaveAsync(Orange); // 先使用自訂顏色，確認會切換回內建燈效
        lights.Config[slot] |= 0x80;    // 流動方向要保留
        var (before, colors) = (lights.Config.ToArray(), lights.Colors.ToArray());
        var wanted = Orange with { Effect = effect, Brightness = 0.5, Speed = 0.75 };
        await Memory.SaveAsync(wanted);
        Assert.Equal((0, id, 0x82, speedAndColor), (lights.Config[9], lights.Config[10], lights.Config[slot], lights.Config[slot + 1]));
        Assert.All(Enumerable.Range(0, 128).Except([9, 10, slot, slot + 1]), i => Assert.Equal(before[i], lights.Config[i]));
        Assert.Equal(colors, lights.Colors);

        var read = (await Memory.ReadAsync())!;
        Assert.Equal((effect, 0.5, 0.75), (read.Effect, read.Brightness, read.Speed));
        Assert.Equal(new Rgb(255, 122, 1), read.ColorOf(KeyLayout.Keys[0])); // 沿用原始顏色
    }

    [Fact]
    public async Task Reads_built_in_effect_changed_on_the_keyboard()
    {
        await Memory.SaveAsync(Orange with { Effect = Effect.Breathing });
        (lights.Config[0x3C], lights.Config[0x3D]) = (1, 0x42); // 用鍵盤快捷鍵改成藍色、最快、最暗
        var read = (await Memory.ReadAsync())!;
        Assert.Equal((Effect.Breathing, 0.25, 1.0, new Rgb(0, 0, 255)), (read.Effect, read.Brightness, read.Speed, read.ColorOf(KeyLayout.Keys[0])));
    }

    [Fact]
    public async Task Breathing_needs_a_color()
    {
        var black = Lighting.Default.Paint(KeyLayout.Keys, Rgb.Black) with { Effect = Effect.Breathing };
        await Assert.ThrowsAsync<InvalidDataException>(() => Memory.SaveAsync(black));
        Assert.Empty(lights.Writes);
    }

    // 選用：以本機的真實備份驗證讀取
    [Fact]
    public async Task Real_light_backup_can_be_read()
    {
        var folder = Environment.GetEnvironmentVariable("AULA_LIGHT_BACKUP");
        if (string.IsNullOrEmpty(folder)) return;
        File.ReadAllBytes(Path.Combine(folder, "led.bin")).CopyTo(lights.Config, 0);
        File.ReadAllBytes(Path.Combine(folder, "colors.bin")).CopyTo(lights.Colors, 0);
        var read = (await Memory.ReadAsync())!;
        Assert.Contains(KeyLayout.Keys, k => read.ColorOf(k) != Rgb.Black);
    }
}
